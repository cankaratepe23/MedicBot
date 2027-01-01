using System.Diagnostics;
using SherpaOnnx;

namespace MedicBot.VoiceLab;

/// <summary>Compares speech recognizers on the same files. Every recognizer uses one thread, as it would on the server.</summary>
internal static class Hearing
{
    public static int Run(string model, string modelFolder, string wavFolder, string output)
    {
        var clock = Stopwatch.StartNew();
        var hear = Create(model, modelFolder);
        Console.WriteLine($"{model}: loaded in {clock.ElapsedMilliseconds} ms");
        var times = new List<(double Audio, double Decode)>();
        using var writer = new StreamWriter(output);
        foreach (var file in Directory.GetFiles(wavFolder, "*.wav").Order())
        {
            var samples = ReadWav(file);
            clock.Restart();
            var text = hear(samples);
            times.Add((samples.Length / 16000.0, clock.Elapsed.TotalSeconds));
            writer.WriteLine($"{Path.GetFileNameWithoutExtension(file)}\t{text.Trim().Replace('\t', ' ').Replace('\n', ' ')}");
        }

        var decode = times.Select(t => t.Decode * 1000).Order().ToArray();
        using var self = Process.GetCurrentProcess();
        Console.WriteLine($"{model}: {times.Count} files, {times.Sum(t => t.Audio) / 60:0.0} min of sound, {times.Sum(t => t.Decode) / times.Sum(t => t.Audio):0.000} x real time, " +
                          $"median {decode[decode.Length / 2]:0} ms, 95% {decode[(int)(decode.Length * 0.95)]:0} ms, peak memory {self.PeakWorkingSet64 / 1048576} MB");
        return 0;
    }

    private static Func<float[], string> Create(string model, string folder)
    {
        if (model == "mihuai")
        {
            var online = new OnlineRecognizerConfig();
            online.FeatConfig.SampleRate = 16000;
            online.FeatConfig.FeatureDim = 80;
            online.ModelConfig.Transducer.Encoder = Path.Combine(folder, "encoder.int8.onnx");
            online.ModelConfig.Transducer.Decoder = Path.Combine(folder, "decoder.int8.onnx");
            online.ModelConfig.Transducer.Joiner = Path.Combine(folder, "joiner.int8.onnx");
            online.ModelConfig.Tokens = Path.Combine(folder, "tokens.txt");
            online.ModelConfig.NumThreads = 1;
            online.DecodingMethod = "modified_beam_search";
            online.MaxActivePaths = 4;
            var streaming = new OnlineRecognizer(online);
            return samples =>
            {
                using var stream = streaming.CreateStream();
                stream.AcceptWaveform(16000, samples);
                stream.AcceptWaveform(16000, new float[8000]);
                stream.InputFinished();
                while (streaming.IsReady(stream))
                {
                    streaming.Decode(stream);
                }

                return streaming.GetResult(stream).Text;
            };
        }

        var config = new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate = 16000;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig.Transducer.Encoder = Path.Combine(folder, "encoder.int8.onnx");
        config.ModelConfig.Transducer.Decoder = Path.Combine(folder, "decoder.int8.onnx");
        config.ModelConfig.Transducer.Joiner = Path.Combine(folder, "joiner.int8.onnx");
        config.ModelConfig.Tokens = Path.Combine(folder, "tokens.txt");
        config.ModelConfig.NumThreads = 1;
        config.DecodingMethod = "greedy_search";

        // From its model card: a workaround for a difference between sherpa-onnx and the software it was trained with.
        var gain = 1f;
        if (model == "kulak")
        {
            config.ModelConfig.ModelType = "nemo_transducer";
            gain = 8f;
        }

        var recognizer = new OfflineRecognizer(config);
        return samples =>
        {
            using var stream = recognizer.CreateStream();
            stream.AcceptWaveform(16000, gain == 1f ? samples : Array.ConvertAll(samples, s => s * gain));
            recognizer.Decode(stream);
            return stream.Result.Text;
        };
    }

    public static float[] ReadWav(string file)
    {
        var bytes = File.ReadAllBytes(file);
        var at = 12;
        while (at + 8 < bytes.Length)
        {
            var size = BitConverter.ToInt32(bytes, at + 4);
            if (bytes.AsSpan(at, 4).SequenceEqual("data"u8))
            {
                var samples = new float[Math.Min(size, bytes.Length - at - 8) / 2];
                for (var i = 0; i < samples.Length; i++)
                {
                    samples[i] = BitConverter.ToInt16(bytes, at + 8 + i * 2) / 32768f;
                }

                return samples;
            }

            at += 8 + size + size % 2;
        }

        throw new InvalidDataException($"No sound in {file}");
    }
}
