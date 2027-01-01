using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MedicBot.Harness;

/// <summary>The real bot, as its own process, in an empty folder and with made-up secrets.</summary>
public sealed class BotProcess : IAsyncDisposable
{
    public const string JwtSecret = "aGFybmVzcy1vbmx5LXNlY3JldC1oYXJuZXNzLW9ubHktc2VjcmV0LTAxMjM0NTY3ODk=";

    private readonly Process _process;
    private readonly StringBuilder _log = new();

    private BotProcess(Process process, string folder, Uri url)
    {
        _process = process;
        Folder = folder;
        Url = url;
    }

    public string Folder { get; }
    public Uri Url { get; }
    public bool HasExited => _process.HasExited;

    public string Log
    {
        get
        {
            lock (_log)
            {
                return _log.ToString();
            }
        }
    }

    public static BotProcess Start(string botDll, string hooksDll, string folder, Uri harnessUrl, TestDatabase database,
        IReadOnlyDictionary<string, string> settings)
    {
        Directory.CreateDirectory(folder);
        var url = new Uri($"http://127.0.0.1:{FreePort()}");
        var start = new ProcessStartInfo("dotnet", [botDll])
        {
            WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };

        // Nothing from your own setup may leak in: no bot settings, and no user secrets (they live under APPDATA or HOME).
        foreach (var key in start.Environment.Keys.Where(IsBotSetting).ToList())
        {
            start.Environment.Remove(key);
        }

        foreach (var key in new[] { "APPDATA", "LOCALAPPDATA", "HOME" })
        {
            start.Environment[key] = Path.Combine(folder, "profile");
        }

        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        start.Environment["ASPNETCORE_URLS"] = url.ToString();
        start.Environment["DOTNET_STARTUP_HOOKS"] = hooksDll;
        start.Environment["ASPNETCORE_HOSTINGSTARTUPASSEMBLIES"] = Path.GetFileNameWithoutExtension(hooksDll);
        start.Environment["HARNESS_URL"] = harnessUrl.ToString();
        start.Environment["MedicBot_Discord__Token"] = "harness-token";
        start.Environment["MedicBot_Discord__OAuthClientId"] = "harness-client";
        start.Environment["MedicBot_Discord__OAuthClientSecret"] = "harness-client-secret";
        start.Environment["MedicBot_Auth__JwtSecret"] = JwtSecret;
        start.Environment["MedicBot_MongoDb__ConnectionString"] = database.ConnectionString;
        start.Environment["MedicBot_MongoDb__Database"] = database.Name;
        start.Environment["MedicBot_Listening__Program"] = "dotnet";
        start.Environment["MedicBot_Listening__Arguments"] = $"\"{typeof(BotProcess).Assembly.Location}\" {FakeListener.Argument} {harnessUrl}";
        start.Environment["MedicBot_Listening__Token"] = FakeListener.Token;
        foreach (var service in new[] { "TurkishDictionaryUrl", "EnglishDictionaryUrl", "PrayerTimesUrl" })
        {
            start.Environment[$"MedicBot_Chat__{service}"] = harnessUrl.ToString();
        }
        foreach (var (key, value) in settings)
        {
            start.Environment[key] = value;
        }

        var bot = new BotProcess(new Process { StartInfo = start }, folder, url);
        bot._process.OutputDataReceived += (_, e) => bot.Append(e.Data);
        bot._process.ErrorDataReceived += (_, e) => bot.Append(e.Data);
        bot._process.Start();
        bot._process.BeginOutputReadLine();
        bot._process.BeginErrorReadLine();
        return bot;
    }

    private static bool IsBotSetting(string key)
    {
        return new[] { "MedicBot_", "Discord__", "MongoDb__", "Auth__", "ASPNETCORE_", "DOTNET_ENVIRONMENT" }
            .Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    private void Append(string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (_log)
        {
            _log.AppendLine(line);
        }
    }

    /// <summary>Waits for the process to end by itself and returns its exit code, or null if it keeps running.</summary>
    public async Task<int?> WaitForExitAsync(TimeSpan timeout)
    {
        using var cancel = new CancellationTokenSource(timeout);
        try
        {
            await _process.WaitForExitAsync(cancel.Token);
            return _process.ExitCode;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited)
        {
            _process.Kill(true);
            await _process.WaitForExitAsync();
        }

        _process.Dispose();
    }

    private static int FreePort()
    {
        // Not the port the system offers: it can offer the same one to a parallel run before the bot has started.
        while (true)
        {
            var port = Random.Shared.Next(20_000, 40_000);
            try
            {
                using var listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                return port;
            }
            catch (SocketException)
            {
                // In use, try another one.
            }
        }
    }
}
