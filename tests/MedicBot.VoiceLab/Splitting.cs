using MedicBot.Listener;

namespace MedicBot.VoiceLab;

/// <summary>Shows which pieces of speech the detector finds in recordings, and what each piece says.</summary>
internal static class Splitting
{
    public static int Run(string modelFolder, string wavFolder, float threshold)
    {
        // The shortest pieces first: they once ended the program.
        using var recognizer = new SpeechRecognizer(modelFolder);
        foreach (var length in new[] { 0, 1, 160, 512, 1600, 4000 })
        {
            recognizer.Recognize(new float[length]);
        }

        // One splitter for everything, as for one person who keeps speaking.
        using var splitter = new SpeechSplitter(modelFolder, threshold);
        var pieces = new List<string>();
        splitter.Ended += speech => pieces.Add($"{speech.Length / 16} ms '{recognizer.Recognize(speech)}'");
        int files = 0, silent = 0;
        foreach (var wav in Directory.GetFiles(wavFolder, "*.wav").Order())
        {
            pieces.Clear();
            var samples = Hearing.ReadWav(wav);
            for (var at = 0; at < samples.Length; at += 320)
            {
                splitter.Add(samples.AsSpan(at, Math.Min(320, samples.Length - at)));
            }

            for (var i = 0; i < 50; i++)
            {
                splitter.Add(new float[320]);
            }

            files++;
            silent += pieces.Count == 0 ? 1 : 0;
            var loudness = Math.Sqrt(samples.Average(s => (double)s * s));
            Console.WriteLine($"{Path.GetFileNameWithoutExtension(wav)} | {samples.Length / 16} ms, loudness {loudness:0.000} | {(pieces.Count == 0 ? "NO SPEECH" : string.Join(" + ", pieces))}");
        }

        Console.WriteLine($"{files} files, no speech found in {silent}");
        return 0;
    }
}
