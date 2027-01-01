using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Concentus;
using MedicBot.Listener;
using MedicBot.Voice;
using MedicBot.Voice.Matching;

namespace MedicBot.VoiceLab;

/// <summary>Everything between Discord and the decision to play, in real time, with several people speaking at once.</summary>
internal static class Chain
{
    private const int People = 8;

    public static async Task<int> RunAsync(string modelFolder, string namesFolder, string jobsFile, string wavFolder, int seconds)
    {
        var jobs = JsonSerializer.Deserialize<Scoring.Job[]>(File.ReadAllText(jobsFile))!
            .Where(j => j.kind is "hey medic" or "talk" && File.Exists(Path.Combine(wavFolder, j.id + ".wav"))).ToArray();
        new Random(5).Shuffle(jobs);
        var matcher = Scoring.Matcher(namesFolder);
        var detector = new VoiceCommandDetector(new WakePhrase(["hey medic", "hey medik"]));
        var commands = new ConcurrentQueue<(VoiceCommand Command, DateTime At)>();
        var heard = new ConcurrentQueue<(ulong User, string Text, DateTime At)>();
        var sync = new Lock();
        await using var pipeline = new SpeechPipeline(modelFolder, e =>
        {
            lock (sync)
            {
                if (e is SpeechStarted started)
                {
                    detector.SpeechStarted(started.GuildId, started.UserId, DateTime.UtcNow);
                }
                else if (e is SpeechHeard speech)
                {
                    heard.Enqueue((speech.UserId, speech.Text, DateTime.UtcNow));
                    if (detector.SpeechHeard(speech.GuildId, speech.UserId, speech.Text, matcher, DateTime.UtcNow) is { } command)
                    {
                        commands.Enqueue((command, DateTime.UtcNow));
                    }
                }
            }
        });
        using var stop = new CancellationTokenSource();
        var ticking = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                await Task.Delay(50);
                lock (sync)
                {
                    foreach (var command in detector.Finished(_ => matcher, DateTime.UtcNow))
                    {
                        commands.Enqueue((command, DateTime.UtcNow));
                    }
                }
            }
        });

        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var clock = Stopwatch.StartNew();
        using var self = Process.GetCurrentProcess();
        var cpu = self.TotalProcessorTime;
        var queue = new ConcurrentQueue<Scoring.Job>(jobs);
        var spoken = new ConcurrentBag<(ulong User, Scoring.Job Job, DateTime Start, DateTime SpeechEnd, DateTime Until)>();
        await Task.WhenAll(Enumerable.Range(1, People).Select(person => Task.Run(async () =>
        {
            ushort sequence = 0;
            await Task.Delay(person * 300);
            while (clock.Elapsed.TotalSeconds < seconds && queue.TryDequeue(out var job))
            {
                var samples = Hearing.ReadWav(Path.Combine(wavFolder, job.id + ".wav"));
                using var encoder = OpusCodecFactory.CreateEncoder(16000, 1, Concentus.Enums.OpusApplication.OPUS_APPLICATION_VOIP);
                encoder.Bitrate = 32000;
                var packet = new byte[1500];
                var start = DateTime.UtcNow;
                var sending = Stopwatch.StartNew();
                for (var at = 0; at + 320 <= samples.Length; at += 320)
                {
                    var length = encoder.Encode(samples.AsSpan(at, 320), 320, packet, packet.Length);
                    pipeline.AddPacket(1, (ulong)person, packet.AsSpan(0, length), sequence++);
                    var wait = (at + 320) / 16.0 - sending.Elapsed.TotalMilliseconds;
                    if (wait > 1)
                    {
                        await Task.Delay((int)wait);
                    }
                }

                // Where the speech ends: the last part that is not nearly silent.
                var last = Array.FindLastIndex(samples, s => Math.Abs(s) > 0.02f);
                await Task.Delay(2000);
                spoken.Add(((ulong)person, job, start, start.AddSeconds(last / 16000.0), DateTime.UtcNow));
            }
        })));
        await stop.CancelAsync();
        await ticking;

        self.Refresh();
        int said = 0, woke = 0, right = 0, wrong = 0, talk = 0, falsePlays = 0;
        var waits = new List<double>();
        foreach (var (user, job, start, speechEnd, until) in spoken)
        {
            var found = commands.Where(c => c.Command.UserId == user && c.At >= start && c.At <= until).ToArray();
            var plays = found.Where(c => c.Command.Match.Track is not null).ToArray();
            if (job.kind == "talk")
            {
                talk++;
                falsePlays += plays.Length;
                continue;
            }

            said++;
            woke += found.Length > 0 ? 1 : 0;
            if (found.Length == 0)
            {
                Console.WriteLine($"  missed '{job.text}', heard: {string.Join(" | ", heard.Where(h => h.User == user && h.At >= start && h.At <= until).Select(h => $"{(h.At - start).TotalSeconds:0.0} {h.Text}"))}");
            }

            if (plays.Length > 0)
            {
                var isRight = Scoring.Same(plays[0].Command.Match.Track!.Id, job.track!);
                _ = isRight ? right++ : wrong++;
                waits.Add((plays[0].At - speechEnd).TotalMilliseconds);
            }
        }

        waits.Sort();
        Console.WriteLine($"{said} commands: understood the phrase {(double)woke / said:0%}, right track {(double)right / said:0%}, wrong track {(double)wrong / said:0%}. " +
                          $"{talk} normal sentences: {falsePlays} false plays. {heard.Count} pieces of speech.");
        Console.WriteLine($"Time from the end of speech to the decision: median {waits[waits.Count / 2]:0} ms, 90% {waits[(int)(waits.Count * 0.9)]:0} ms. " +
                          $"CPU {(self.TotalProcessorTime - cpu).TotalSeconds / clock.Elapsed.TotalSeconds:0%} of one core for {People} people, memory {self.WorkingSet64 / 1048576} MB");
        return 0;
    }
}
