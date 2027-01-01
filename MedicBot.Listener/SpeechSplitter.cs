using SherpaOnnx;

namespace MedicBot.Listener;

/// <summary>Cuts the sound of one person into pieces of speech, at short pauses.</summary>
public sealed class SpeechSplitter : IDisposable
{
    /// <summary>A pause this long ends a piece. Short, because the bot can join pieces but cannot take back waiting time.</summary>
    public static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(250);

    private const int Window = 512;
    private const int Rate = SpeechRecognizer.SampleRate;

    // The detector notices speech late, so keep some sound from before.
    private const int Before = Rate * 4 / 10;
    private const int Longest = Rate * 6;

    private readonly VoiceActivityDetector _detector;
    private readonly List<float> _sound = [];
    private readonly List<float> _pending = [];
    private bool _isSpeaking;

    /// <param name="modelFolder">Contains silero_vad.onnx.</param>
    /// <param name="threshold">How sure the detector must be that it hears speech, from 0 to 1.</param>
    public SpeechSplitter(string modelFolder, float threshold = 0.5f)
    {
        var config = new VadModelConfig { SampleRate = Rate, NumThreads = 1 };
        config.SileroVad.Model = SpeechRecognizer.ExistingFile(modelFolder, "silero_vad.onnx");
        config.SileroVad.Threshold = threshold;
        config.SileroVad.MinSilenceDuration = (float)Pause.TotalSeconds;
        config.SileroVad.MinSpeechDuration = 0.1f;
        config.SileroVad.MaxSpeechDuration = 3600;
        config.SileroVad.WindowSize = Window;
        _detector = new VoiceActivityDetector(config, 10);
    }

    public event Action? Started;

    /// <summary>Speech with a little silence around it.</summary>
    public event Action<float[]>? Ended;

    /// <summary>Nobody is speaking, so the rest of the silence does not need to be added.</summary>
    public bool IsIdle => !_isSpeaking && _pending.Count == 0;

    public void Add(ReadOnlySpan<float> samples)
    {
        _pending.AddRange(samples);
        var used = 0;
        for (; used + Window <= _pending.Count; used += Window)
        {
            AddWindow(_pending.GetRange(used, Window).ToArray());
        }

        _pending.RemoveRange(0, used);
    }

    /// <summary>Forgets everything that was heard.</summary>
    public void Clear()
    {
        _sound.Clear();
        _pending.Clear();
        _isSpeaking = false;
        _detector.Reset();
    }

    private void AddWindow(float[] window)
    {
        _detector.AcceptWaveform(window);
        while (!_detector.IsEmpty())
        {
            // The detector also collects the speech. We do it ourselves, to choose how much silence stays.
            _detector.Pop();
        }

        _sound.AddRange(window);
        var wasSpeaking = _isSpeaking;
        _isSpeaking = _detector.IsSpeechDetected();
        if (_isSpeaking && !wasSpeaking)
        {
            Started?.Invoke();
        }

        if (wasSpeaking && (!_isSpeaking || _sound.Count >= Longest))
        {
            var speech = _sound.ToArray();
            _sound.Clear();
            Ended?.Invoke(speech);
            if (_isSpeaking)
            {
                // Cut because it was too long. The person goes on.
                Started?.Invoke();
            }
        }
        else if (!_isSpeaking && _sound.Count > Before)
        {
            _sound.RemoveRange(0, _sound.Count - Before);
        }
    }

    public void Dispose() => _detector.Dispose();
}
