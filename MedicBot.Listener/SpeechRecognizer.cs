using SherpaOnnx;

namespace MedicBot.Listener;

/// <summary>Turkish speech to text with a model of 29 MB. Takes about 40 ms for a command, on one thread.</summary>
public sealed class SpeechRecognizer : IDisposable
{
    public const int SampleRate = 16000;

    private const int Shortest = SampleRate / 2;

    private readonly OfflineRecognizer _recognizer;

    /// <param name="modelFolder">Contains encoder.int8.onnx, decoder.int8.onnx, joiner.int8.onnx and tokens.txt.</param>
    public SpeechRecognizer(string modelFolder)
    {
        var config = new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate = SampleRate;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig.Transducer.Encoder = ExistingFile(modelFolder, "encoder.int8.onnx");
        config.ModelConfig.Transducer.Decoder = ExistingFile(modelFolder, "decoder.int8.onnx");
        config.ModelConfig.Transducer.Joiner = ExistingFile(modelFolder, "joiner.int8.onnx");
        config.ModelConfig.Tokens = ExistingFile(modelFolder, "tokens.txt");
        config.ModelConfig.NumThreads = 1;
        config.DecodingMethod = "greedy_search";
        _recognizer = new OfflineRecognizer(config);
    }

    public string Recognize(float[] samples)
    {
        // The model cannot work with almost no sound, and then ends the whole program.
        if (samples.Length < Shortest)
        {
            Array.Resize(ref samples, Shortest);
        }

        using var stream = _recognizer.CreateStream();
        stream.AcceptWaveform(SampleRate, samples);
        _recognizer.Decode(stream);
        return stream.Result.Text.Trim();
    }

    public void Dispose() => _recognizer.Dispose();

    // The library crashes the whole process if a file is missing, so check first.
    internal static string ExistingFile(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        return File.Exists(path) ? path : throw new FileNotFoundException("A file of the speech model is missing.", path);
    }
}
