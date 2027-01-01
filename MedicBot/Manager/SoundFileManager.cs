using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using MedicBot.Options;
using Microsoft.Extensions.Options;
using Serilog;

namespace MedicBot.Manager;

/// <summary>Uses FFmpeg if it is installed. Without it, only the first bytes of a file are checked.</summary>
public class SoundFileManager : ISoundFileManager
{
    // Files can name other files and addresses inside (playlists do). So only these formats, and nothing from the network.
    private static readonly string[] OnlyKnownFiles =
        ["-protocol_whitelist", "file", "-format_whitelist", "mp3,mov,ogg,matroska,webm,wav,flac,aac"];

    private static readonly (string Format, string Extension)[] Extensions =
        [("mp3", ".mp3"), ("m4a", ".m4a"), ("ogg", ".ogg"), ("webm", ".webm"), ("wav", ".wav"), ("flac", ".flac"), ("aac", ".aac")];

    // Photos from phones (HEIC, AVIF) are in the same container as m4a. These are the starts of the names of their kinds.
    private static readonly string[] PhotoKinds = ["he", "mif", "msf", "avi"];

    private readonly UploadOptions _options;

    // The server also plays the sounds. Two at a time leave room for that.
    private readonly SemaphoreSlim _running = new(2);

    public SoundFileManager(IOptions<UploadOptions> options)
    {
        _options = options.Value;
    }

    public async Task<SoundInfo?> InspectAsync(string path)
    {
        var knownStart = GetExtensionFromStart(path);
        var result = await RunAsync(_options.FfprobePath, TimeSpan.FromSeconds(20),
            ["-v", "error", ..OnlyKnownFiles, "-show_entries", "format=format_name,duration,probe_score:stream=codec_type", "-of", "json", Path.GetFullPath(path)]);
        if (result is null)
        {
            return knownStart is null ? null : new SoundInfo(knownStart, null);
        }

        if (result.ExitCode != 0)
        {
            return null;
        }

        using var json = JsonDocument.Parse(result.Output);
        if (!json.RootElement.TryGetProperty("format", out var format) ||
            !json.RootElement.TryGetProperty("streams", out var streams) ||
            !streams.EnumerateArray().Any(s => s.TryGetProperty("codec_type", out var type) && type.GetString() == "audio"))
        {
            return null;
        }

        // With a very low score ffprobe is only guessing. It takes some other files for an MP3.
        if (knownStart is null && format.GetProperty("probe_score").GetInt32() < 5)
        {
            return null;
        }

        var names = format.GetProperty("format_name").GetString()!.Split(',');
        var extension = Extensions.FirstOrDefault(e => names.Contains(e.Format)).Extension;
        if (extension is null)
        {
            return null;
        }

        // Recordings made in a browser do not say how long they are.
        var duration = format.TryGetProperty("duration", out var seconds) ? ToDuration(seconds.GetString()) : await MeasureAsync(path);
        return new SoundInfo(extension, duration);
    }

    public async Task<string?> GetExtensionAsync(string path, string fileName)
    {
        return GetExtensionFromStart(path) switch
        {
            // Starting FFmpeg for each text or picture in a large archive would take minutes.
            null when !HasSoundName(fileName) => null,
            // The last two can also hold a video without sound.
            null or ".m4a" or ".webm" => (await InspectAsync(path))?.Extension,
            var extension => extension
        };
    }

    private static bool HasSoundName(string fileName)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        return extension == ".mp4" || Extensions.Any(e => e.Extension == extension);
    }

    public async Task<string?> ConvertToM4aAsync(string path)
    {
        var target = path + "-converted.m4a";
        var result = await RunAsync(_options.FfmpegPath, TimeSpan.FromMinutes(2),
            ["-nostdin", "-v", "error", ..OnlyKnownFiles, "-i", Path.GetFullPath(path), "-map", "0:a:0", "-c:a", "aac", "-b:a", "192k",
                "-movflags", "+faststart", "-n", Path.GetFullPath(target)]);
        if (result is { ExitCode: 0 } && new FileInfo(target) is { Exists: true, Length: > 0 })
        {
            return target;
        }

        File.Delete(target);
        return null;
    }

    /// <summary>Reads to the end and takes the time of the last piece.</summary>
    private async Task<TimeSpan?> MeasureAsync(string path)
    {
        var result = await RunAsync(_options.FfprobePath, TimeSpan.FromSeconds(20),
            ["-v", "error", ..OnlyKnownFiles, "-select_streams", "a:0", "-show_entries", "packet=pts_time", "-of", "csv=p=0", Path.GetFullPath(path)]);
        var last = result?.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        return ToDuration(last?.TrimEnd(','));
    }

    private static TimeSpan? ToDuration(string? seconds)
    {
        return double.TryParse(seconds, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value is >= 0 and < 1_000_000
            ? TimeSpan.FromSeconds(value)
            : null;
    }

    private sealed record ProgramResult(int ExitCode, string Output);

    /// <summary>Returns null if the program is not installed. Stopped after the time limit, with an exit code of -1.</summary>
    private async Task<ProgramResult?> RunAsync(string program, TimeSpan timeLimit, string[] arguments)
    {
        await _running.WaitAsync();
        try
        {
            // A list of arguments, never one text: nothing in it can become another option or command.
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo(program, arguments)
                {
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
                }
            };
            try
            {
                process.Start();
            }
            catch (Win32Exception e)
            {
                Log.Warning("Could not start {Program}: {Reason}", program, e.Message);
                return null;
            }

            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(timeLimit);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                Log.Warning("{Program} took too long and was stopped", program);
                process.Kill(true);
                await process.WaitForExitAsync();
                return new ProgramResult(-1, "");
            }

            if (process.ExitCode != 0)
            {
                Log.Information("{Program} ended with {ExitCode}: {Errors}", program, process.ExitCode, (await errors).Trim());
            }

            return new ProgramResult(process.ExitCode, await output);
        }
        finally
        {
            _running.Release();
        }
    }

    private static string? GetExtensionFromStart(string path)
    {
        Span<byte> start = stackalloc byte[12];
        using (var file = File.OpenRead(path))
        {
            start = start[..file.ReadAtLeast(start, start.Length, false)];
        }

        if (start.Length < 12)
        {
            return null;
        }

        return start switch
        {
            _ when start.StartsWith("ID3"u8) => ".mp3",
            _ when start.StartsWith("OggS"u8) => ".ogg",
            _ when start.StartsWith("fLaC"u8) => ".flac",
            _ when start.StartsWith("RIFF"u8) && start[8..].StartsWith("WAVE"u8) => ".wav",
            _ when start[4..].StartsWith("ftyp"u8) => IsPhoto(start[8..]) ? null : ".m4a",
            _ when start.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3]) => ".webm",
            // Eleven bits that are set start each piece of an MP3 or AAC file. The next bits tell which one it is.
            [0xFF, var second, ..] when (second & 0xF6) == 0xF0 => ".aac",
            [0xFF, var second, ..] when (second & 0xE0) == 0xE0 && (second & 0x06) != 0 && (second & 0x18) != 0x08 => ".mp3",
            _ => null
        };
    }

    private static bool IsPhoto(ReadOnlySpan<byte> kind)
    {
        var text = Encoding.ASCII.GetString(kind);
        return PhotoKinds.Any(k => text.StartsWith(k, StringComparison.Ordinal));
    }
}
