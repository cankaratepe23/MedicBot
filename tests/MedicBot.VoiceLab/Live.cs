using System.Diagnostics;
using System.Diagnostics.Metrics;
using Concentus;
using MedicBot.Listener;
using MedicBot.Voice;
using Microsoft.Extensions.Configuration;
using NetCord;
using NetCord.Gateway.Voice;
using NetCord.Rest;

namespace MedicBot.VoiceLab;

/// <summary>Uses the bot's own listener on real Discord, and speaks at the same time over the same connection.</summary>
internal static class Live
{
    private static bool IsTestChannel(IGuildChannel channel) => channel.Name.Contains("test", StringComparison.OrdinalIgnoreCase);

    public static async Task<int> RunAsync(ulong channelId, string modelFolder, int seconds, string[] wavs)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        // From the user secrets, and never printed.
        var config = new ConfigurationBuilder().AddUserSecrets(typeof(Live).Assembly).Build();
        var token = config["Token"] ?? throw new InvalidOperationException("Set the user secret Token.");
        ulong guildId;
        using (var rest = new RestClient(new BotToken(token)))
        {
            var channel = (IGuildChannel)await rest.GetChannelAsync(channelId);
            if (!IsTestChannel(channel))
            {
                Console.WriteLine($"'{channel.Name}' is not a test channel. This test prints what people say, so it only joins channels with \"test\" in their name.");
                return 1;
            }

            guildId = channel.GuildId;
        }

        var clock = Stopwatch.StartNew();
        var sync = new Lock();
        void Print(string text)
        {
            lock (sync)
            {
                Console.WriteLine($"{clock.Elapsed.TotalSeconds,7:0.00}  {text}");
            }
        }

        // What the voice library reports: messages about the connection and encryption, and what happened to the packets.
        var counters = new Dictionary<string, long>();
        using var meter = new MeterListener();
        meter.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name.Contains("Voice") && instrument.Name.Contains("receive") && !instrument.Name.Contains("bytes") && !instrument.Name.Contains("size"))
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        meter.SetMeasurementEventCallback<int>((instrument, value, tags, _) =>
        {
            var key = instrument.Name;
            foreach (var tag in tags)
            {
                key += " " + tag.Value;
            }

            if (key.Contains("Dave") || key.Contains("Client") || key.Contains("Speaking"))
            {
                Print(key);
            }

            lock (counters)
            {
                counters[key] = counters.GetValueOrDefault(key) + value;
            }
        });
        using var everySecond = new Timer(_ =>
        {
            string[] packets;
            lock (counters)
            {
                packets = [..counters.Where(c => c.Key.Contains("udp") && c.Value > 0).Select(c => $"{c.Key}: {c.Value}")];
                foreach (var key in counters.Keys.Where(k => k.Contains("udp")).ToArray())
                {
                    counters[key] = 0;
                }
            }

            if (packets.Length > 0)
            {
                Print("in the last second: " + string.Join(", ", packets));
            }
        }, null, 1000, 1000);
        meter.Start();

        await using var listener = new DiscordListener(token, modelFolder, e => Print(e.ToString()), Print);
        await listener.StartAsync();
        await Task.Delay(1500);
        await listener.JoinAsync(new JoinRequest(guildId, channelId, []));
        var voice = listener.GetVoice(guildId)!;
        var people = Task.Run(async () =>
        {
            // For the test, listen to everyone who is there, also bots.
            var known = 0;
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                if (voice.Cache.SsrcUsers.Count != known)
                {
                    known = voice.Cache.SsrcUsers.Count;
                    await listener.JoinAsync(new JoinRequest(guildId, channelId, [..voice.Cache.SsrcUsers.Values]));
                }

                await Task.Delay(200);
            }
        });
        if (wavs.Length > 0)
        {
            await Task.Delay(1500);
            await voice.EnterSpeakingStateAsync(new SpeakingProperties(SpeakingFlags.Microphone));
            using var stream = voice.CreateVoiceStream();
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                foreach (var wav in wavs)
                {
                    Print($"speaking {Path.GetFileName(wav)}");
                    await SpeakAsync(stream, Hearing.ReadWav(wav));
                    await Task.Delay(1000);
                }
            }
        }

        await people;
        lock (counters)
        {
            foreach (var (name, count) in counters.OrderBy(c => c.Key))
            {
                Print($"{name}: {count}");
            }
        }

        return 0;
    }

    /// <summary>Joins a test channel, and shows which track MedicBot would play for what people there say.</summary>
    public static async Task<int> TryAsync(ulong channelId, string modelFolder, string namesFolder, int seconds)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        // From the user secrets, and never printed.
        var token = new ConfigurationBuilder().AddUserSecrets(typeof(Live).Assembly).Build()["Token"]
                    ?? throw new InvalidOperationException("Set the user secret Token.");
        ulong guildId;
        using (var rest = new RestClient(new BotToken(token)))
        {
            var channel = (IGuildChannel)await rest.GetChannelAsync(channelId);
            if (!IsTestChannel(channel))
            {
                Console.WriteLine($"'{channel.Name}' is not a test channel. This test prints what people say, so it only joins channels with \"test\" in their name.");
                return 1;
            }

            guildId = channel.GuildId;
        }

        var trial = new Trial(Scoring.Matcher(namesFolder), Console.WriteLine);
        await using var listener = new DiscordListener(token, modelFolder, trial.Handle, _ => { });
        await listener.StartAsync();
        await Task.Delay(1500);
        await listener.JoinAsync(new JoinRequest(guildId, channelId, []));
        var voice = listener.GetVoice(guildId)!;
        Console.WriteLine($"Ready for {seconds} seconds. Say \"hey medic\" and the name of a sound. Ctrl+C stops earlier.");
        var clock = Stopwatch.StartNew();
        var known = 0;
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            if (voice.Cache.SsrcUsers.Count != known)
            {
                known = voice.Cache.SsrcUsers.Count;
                await listener.JoinAsync(new JoinRequest(guildId, channelId, [..voice.Cache.SsrcUsers.Values]));
            }

            trial.Tick();
            await Task.Delay(50);
        }

        trial.PrintSummary();
        return 0;
    }

    /// <summary>Starts the real listener program and talks to it like MedicBot does.</summary>
    public static async Task<int> RunProgramAsync(ulong channelId, ulong speaker, string modelFolder, int seconds)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var token = new ConfigurationBuilder().AddUserSecrets(typeof(Live).Assembly).Build()["Token"]!;
        ulong guildId;
        using (var rest = new RestClient(new BotToken(token)))
        {
            var channel = (IGuildChannel)await rest.GetChannelAsync(channelId);
            if (!IsTestChannel(channel))
            {
                Console.WriteLine($"'{channel.Name}' is not a test channel.");
                return 1;
            }

            guildId = channel.GuildId;
        }

        var utf8 = new System.Text.UTF8Encoding(false);
        using var process = Process.Start(new ProcessStartInfo("dotnet", [typeof(DiscordListener).Assembly.Location])
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, StandardInputEncoding = utf8, StandardOutputEncoding = utf8
        })!;
        var clock = Stopwatch.StartNew();
        var reading = Task.Run(async () =>
        {
            while (await process.StandardOutput.ReadLineAsync() is { } line)
            {
                Console.WriteLine($"{clock.Elapsed.TotalSeconds,7:0.00}  {line}");
            }
        });
        Task SendAsync(ListenerRequest request) => process.StandardInput.WriteLineAsync(System.Text.Json.JsonSerializer.Serialize(request));
        await SendAsync(new StartRequest(token, modelFolder));
        await SendAsync(new JoinRequest(guildId, channelId, [speaker]));
        await process.StandardInput.FlushAsync();
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        process.StandardInput.Close();
        await process.WaitForExitAsync();
        await reading;
        Console.WriteLine($"{clock.Elapsed.TotalSeconds,7:0.00}  ended with code {process.ExitCode}, {clock.Elapsed.TotalSeconds - seconds:0.0} s after it was asked to");
        return process.ExitCode;
    }

    private static async Task SpeakAsync(Stream stream, float[] samples)
    {
        using var encoder = OpusCodecFactory.CreateEncoder(48000, 2, Concentus.Enums.OpusApplication.OPUS_APPLICATION_AUDIO);
        encoder.Bitrate = 64000;
        var pcm = new float[960 * 2];
        var packet = new byte[1500];
        for (var start = 0; start < samples.Length; start += 320)
        {
            for (var i = 0; i < 960; i++)
            {
                var at = start + i / 3.0;
                var index = (int)at;
                var a = index < samples.Length ? samples[index] : 0;
                var b = index + 1 < samples.Length ? samples[index + 1] : 0;
                pcm[i * 2] = pcm[i * 2 + 1] = (float)(a + (b - a) * (at - index));
            }

            await stream.WriteAsync(packet.AsMemory(0, encoder.Encode(pcm, 960, packet, packet.Length)));
        }

        for (var i = 0; i < 5; i++)
        {
            await stream.WriteAsync(new byte[] { 0xF8, 0xFF, 0xFE });
        }
    }
}
