using System.Diagnostics;
using System.Threading.Channels;
using MedicBot.Voice;

namespace MedicBot.Listener;

/// <summary>From Opus packets of many people to text. One thread decodes, and one recognizes.</summary>
public sealed class SpeechPipeline : IAsyncDisposable
{
    private const int MaxSpeakers = 8;
    private static readonly TimeSpan TooOld = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(40);

    private readonly string _modelFolder;
    private readonly SpeechRecognizer _recognizer;
    private readonly Action<ListenerEvent> _send;
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<(ulong Guild, ulong User), SpeakerDecoder> _speakers = [];

    private readonly Channel<Packet> _packets = Channel.CreateBounded<Packet>(
        new BoundedChannelOptions(2000) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });

    // When there is too much to do, the oldest speech is dropped: nobody is waiting for it any more.
    private readonly Channel<Speech> _speech;

    private readonly Task _work;

    /// <param name="modelFolder">The folder with the speech models.</param>
    /// <param name="send">Called for <see cref="SpeechStarted" /> and <see cref="SpeechHeard" />, from different threads.</param>
    public SpeechPipeline(string modelFolder, Action<ListenerEvent> send)
    {
        _modelFolder = modelFolder;
        _send = send;
        // Every piece gets an answer, also one that is dropped.
        _speech = Channel.CreateBounded<Speech>(new BoundedChannelOptions(8) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest },
            dropped => Answer(dropped, ""));
        _recognizer = new SpeechRecognizer(modelFolder);
        // A missing file must show now, and not when the first person speaks.
        new SpeechSplitter(modelFolder).Dispose();
        // The first recognition is slower, so do it before somebody waits for it.
        _recognizer.Recognize(new float[SpeechRecognizer.SampleRate]);
        var decoding = Task.Run(DecodeAsync);
        var recognizing = Task.Run(RecognizeAsync);
        _work = Task.WhenAll(decoding, recognizing);
        Failed = Task.WhenAny(decoding, recognizing).Unwrap();
    }

    /// <summary>Ends when the work ends. With an exception if it failed, and then nothing is heard any more.</summary>
    public Task Failed { get; }

    public void AddPacket(ulong guild, ulong user, ReadOnlySpan<byte> frame, ushort sequence) =>
        _packets.Writer.TryWrite(new Packet(guild, user, frame.ToArray(), sequence, DateTime.UtcNow));

    private async Task DecodeAsync()
    {
        try
        {
            var lastTick = DateTime.UtcNow;
            while (true)
            {
                var hasPacket = _packets.Reader.TryRead(out var packet);
                if (hasPacket)
                {
                    GetSpeaker(packet!)?.AddPacket(packet!.Frame, packet.Sequence, packet.Received);
                }

                var now = DateTime.UtcNow;
                // Only when all packets are used. Otherwise a short delay here would look like silence in the middle of a word.
                if (!hasPacket && now - lastTick >= Tick)
                {
                    lastTick = now;
                    foreach (var (key, speaker) in _speakers)
                    {
                        speaker.AddMissingSilence(now);
                        if (now - speaker.LastPacket > TimeSpan.FromMinutes(2))
                        {
                            speaker.Dispose();
                            _speakers.Remove(key);
                        }
                    }
                }

                if (!hasPacket)
                {
                    _stop.Token.ThrowIfCancellationRequested();
                    await Task.Delay(10, _stop.Token);
                }
            }
        }
        catch (OperationCanceledException)
        {
            foreach (var speaker in _speakers.Values)
            {
                speaker.Dispose();
            }
        }
    }

    private SpeakerDecoder? GetSpeaker(Packet packet)
    {
        var key = (packet.Guild, packet.User);
        if (_speakers.TryGetValue(key, out var speaker))
        {
            return speaker;
        }

        if (_speakers.Count >= MaxSpeakers)
        {
            // Make room by leaving out the person who has been silent for longest, but nobody who is speaking now.
            var (quietKey, quiet) = _speakers.MinBy(s => s.Value.LastPacket);
            if (packet.Received - quiet.LastPacket < TimeSpan.FromSeconds(5))
            {
                return null;
            }

            quiet.Dispose();
            _speakers.Remove(quietKey);
        }

        return _speakers[key] = new SpeakerDecoder(_modelFolder,
            () => _send(new SpeechStarted(packet.Guild, packet.User)),
            samples => _speech.Writer.TryWrite(new Speech(packet.Guild, packet.User, samples, Stopwatch.GetTimestamp())));
    }

    private async Task RecognizeAsync()
    {
        try
        {
            await foreach (var speech in _speech.Reader.ReadAllAsync(_stop.Token))
            {
                // Always answer, also without text. The bot waits for the end of everything that started.
                var text = Stopwatch.GetElapsedTime(speech.Ended) > TooOld ? "" : _recognizer.Recognize(speech.Samples);
                Answer(speech, text);
            }
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
    }

    private void Answer(Speech speech, string text) => _send(new SpeechHeard(speech.Guild, speech.User, text,
        speech.Samples.Length * 1000 / SpeechRecognizer.SampleRate, (int)Stopwatch.GetElapsedTime(speech.Ended).TotalMilliseconds));

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _work.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _recognizer.Dispose();
    }

    private sealed record Packet(ulong Guild, ulong User, byte[] Frame, ushort Sequence, DateTime Received);

    private sealed record Speech(ulong Guild, ulong User, float[] Samples, long Ended);
}
