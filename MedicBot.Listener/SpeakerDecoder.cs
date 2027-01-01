using Concentus;

namespace MedicBot.Listener;

/// <summary>Turns the packets of one person into sound, and the sound into pieces of speech.</summary>
internal sealed class SpeakerDecoder : IDisposable
{
    private const int Rate = SpeechRecognizer.SampleRate;

    // Discord sends nothing while a person is silent. After this time without a packet, silence is added instead.
    private static readonly TimeSpan PacketGap = TimeSpan.FromMilliseconds(100);

    private readonly IOpusDecoder _decoder = OpusCodecFactory.CreateDecoder(Rate, 1);
    private readonly SpeechSplitter _splitter;
    private readonly float[] _samples = new float[Rate * 120 / 1000];
    private ushort? _lastSequence;
    private int _lastLength = Rate / 50;
    private int _lost;
    private DateTime _filledUntil;

    public SpeakerDecoder(string modelFolder, Action started, Action<float[]> ended)
    {
        _splitter = new SpeechSplitter(modelFolder);
        _splitter.Started += started;
        _splitter.Ended += ended;
    }

    public DateTime LastPacket { get; private set; }

    public void AddPacket(ReadOnlySpan<byte> frame, ushort sequence, DateTime now)
    {
        if (now - LastPacket >= PacketGap)
        {
            // After a break, the numbers can start anywhere, for example when the person joined again.
            _lastSequence = null;
        }

        LastPacket = _filledUntil = now;
        if (_lastSequence is { } last)
        {
            var step = (short)(ushort)(sequence - last);
            if (step <= 0)
            {
                // Late or repeated. Its place is already filled.
                return;
            }

            _lost = Math.Min(step - 1, 5);
        }

        _lastSequence = sequence;
        try
        {
            for (; _lost > 0; _lost--)
            {
                _splitter.Add(_samples.AsSpan(0, _decoder.Decode([], _samples, _lastLength)));
            }

            _lastLength = _decoder.Decode(frame, _samples, _samples.Length);
        }
        catch (OpusException)
        {
            _lost = 0;
            _decoder.ResetState();
            return;
        }

        _splitter.Add(_samples.AsSpan(0, _lastLength));
    }

    /// <summary>Call this often: it ends a piece of speech when the packets stop.</summary>
    public void AddMissingSilence(DateTime now)
    {
        if (_splitter.IsIdle || now - LastPacket < PacketGap)
        {
            return;
        }

        var missing = Math.Min((int)((now - _filledUntil).TotalSeconds * Rate), Rate);
        _filledUntil = now;
        _splitter.Add(new float[missing]);
        // A new packet does not follow the last one, so nothing was lost.
        _lastSequence = null;
    }

    public void Dispose()
    {
        _splitter.Dispose();
        _decoder.Dispose();
    }
}
