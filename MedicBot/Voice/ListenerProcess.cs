using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using MedicBot.Options;
using Serilog;

namespace MedicBot.Voice;

/// <summary>Runs the listener program. It is a separate program so that a crash in it cannot stop the bot.</summary>
public sealed class ListenerProcess(ListeningOptions options) : IAsyncDisposable
{
    // How long to wait before the next start, depending on the number of starts in the last half hour.
    private static readonly TimeSpan[] WaitBeforeStart =
        [TimeSpan.Zero, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10)];

    private static readonly TimeSpan StartsCountFor = TimeSpan.FromMinutes(30);

    // What a .NET program needs. Everything else stays out, above all the bot's own secrets.
    private static readonly string[] PassedOn =
        ["PATH", "HOME", "USER", "LANG", "TMPDIR", "TEMP", "TMP", "SystemRoot", "SystemDrive", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "DOTNET_ROOT"];

    private readonly Channel<ListenerEvent> _events = Channel.CreateUnbounded<ListenerEvent>(new UnboundedChannelOptions { SingleReader = true });
    private readonly List<DateTime> _starts = [];
    private Process? _process;

    public bool IsRunning => _process is { HasExited: false };

    public bool TryRead(out ListenerEvent? e) => _events.Reader.TryRead(out e);

    /// <summary>Starts the program if it is not running. Returns false if that is not possible.</summary>
    public async Task<bool> EnsureStartedAsync()
    {
        if (IsRunning)
        {
            return true;
        }

        _starts.RemoveAll(start => DateTime.UtcNow - start > StartsCountFor);
        if (_starts.Count > 0 && DateTime.UtcNow - _starts[^1] < WaitBeforeStart[Math.Min(_starts.Count, WaitBeforeStart.Length - 1)])
        {
            return false;
        }

        _starts.Add(DateTime.UtcNow);
        _process?.Dispose();
        var start = new ProcessStartInfo(options.Program!, options.Arguments)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        var environment = PassedOn.Select(name => (name, Value: Environment.GetEnvironmentVariable(name))).Where(v => v.Value is not null).ToArray();
        start.Environment.Clear();
        foreach (var (name, value) in environment)
        {
            start.Environment[name] = value;
        }

        var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => OnOutput(e.Data);
        process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
            {
                Log.Information("Voice listener: {Message}", e.Data);
            }
        };
        try
        {
            process.Start();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException)
        {
            Log.Error(e, "The voice listener could not be started. Check the setting Listening:Program");
            process.Dispose();
            return false;
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _process = process;
        Log.Information("Started the voice listener");
        return await SendAsync(new StartRequest(options.Token!, options.ModelFolder));
    }

    public async Task<bool> SendAsync(ListenerRequest request)
    {
        try
        {
            if (!IsRunning)
            {
                return false;
            }

            await _process!.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request));
            await _process.StandardInput.FlushAsync();
            return true;
        }
        catch (Exception e) when (e is IOException or InvalidOperationException)
        {
            Log.Warning("The voice listener does not answer: {Message}", e.Message);
            return false;
        }
    }

    public async Task StopAsync()
    {
        if (_process is not { } process)
        {
            return;
        }

        _process = null;
        try
        {
            if (!process.HasExited)
            {
                // The end of its input asks it to leave the channel and stop.
                process.StandardInput.Close();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await process.WaitForExitAsync(timeout.Token);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or InvalidOperationException)
        {
            try
            {
                process.Kill(true);
            }
            catch (InvalidOperationException)
            {
                // It has just stopped by itself.
            }
        }

        process.Dispose();
        // Stopped on purpose, so this was not a failure.
        _starts.Clear();
    }

    private void OnOutput(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        try
        {
            if (JsonSerializer.Deserialize<ListenerEvent>(line) is { } e)
            {
                _events.Writer.TryWrite(e);
            }
        }
        catch (JsonException)
        {
            // Not the line itself: it can contain speech.
            Log.Warning("The voice listener wrote something that is not an event");
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
