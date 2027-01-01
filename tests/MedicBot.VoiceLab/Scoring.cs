using System.Text.Json;
using MedicBot.Voice.Matching;

namespace MedicBot.VoiceLab;

internal static class Scoring
{
    internal sealed record Job(string id, string text, string kind, string? track, string voice);

    private static readonly Dictionary<string, string[]> Phrases = new()
    {
        ["hey medic"] = ["hey medic", "hey medik"], ["medic"] = ["medic", "medik"], ["medicbot"] = ["medicbot", "medikbot"]
    };

    public static int Commands(string namesFolder, string jobsFile, string[] heardFiles)
    {
        var jobs = JsonSerializer.Deserialize<Job[]>(File.ReadAllText(jobsFile))!.ToDictionary(j => j.id);
        var matcher = Matcher(namesFolder);
        foreach (var file in heardFiles)
        {
            var heard = Read(file).Where(h => jobs.ContainsKey(h.Id)).ToArray();
            foreach (var (phrase, spellings) in Phrases)
            {
                foreach (var limit in new[] { 0.15, 0.26, 0.38 })
                {
                    var wake = new WakePhrase(spellings, limit);
                    int said = 0, woke = 0, right = 0, wrong = 0, falseWakes = 0, falsePlays = 0, others = 0;
                    var examples = new List<string>();
                    foreach (var (id, text) in heard)
                    {
                        var job = jobs[id];
                        var rest = wake.Remove(text);
                        var played = rest is null ? null : matcher.Find(rest.Rest).Track;
                        if (job.kind == phrase)
                        {
                            said++;
                            woke += rest is null ? 0 : 1;
                            right += played is not null && Same(played.Id, job.track!) ? 1 : 0;
                            wrong += played is not null && !Same(played.Id, job.track!) ? 1 : 0;
                        }
                        else if (job.kind == "talk" && !job.text.Contains("medik", StringComparison.OrdinalIgnoreCase))
                        {
                            others++;
                            falseWakes += rest is null ? 0 : 1;
                            falsePlays += played is null ? 0 : 1;
                            if (rest is not null)
                            {
                                examples.Add(text);
                            }
                        }
                    }

                    if (said > 0)
                    {
                        Console.WriteLine($"{Path.GetFileNameWithoutExtension(file),-16} '{phrase}' limit {limit:0.00}: woke {(double)woke / said,6:0.0%}, right {(double)right / said,6:0.0%}, wrong {(double)wrong / said,5:0.0%} of {said} | " +
                                          $"normal talk: woke {falseWakes}, played {falsePlays} of {others} {string.Join(" / ", examples.Take(3))}");
                    }
                }
            }
        }

        return 0;
    }

    /// <summary>Lists the commands that did not play the right track, and the closest names.</summary>
    public static int Misses(string namesFolder, string jobsFile, string heardFile)
    {
        var jobs = JsonSerializer.Deserialize<Job[]>(File.ReadAllText(jobsFile))!.ToDictionary(j => j.id);
        var matcher = Matcher(namesFolder);
        var wake = new WakePhrase(Phrases["hey medic"], 0.38);
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        foreach (var (id, text) in Read(heardFile).Where(h => jobs.TryGetValue(h.Id, out var job) && job.kind == "hey medic"))
        {
            var rest = wake.Remove(text);
            var result = rest is null ? null : matcher.Find(rest.Rest);
            if (result?.Track is { } played && Same(played.Id, jobs[id].track!))
            {
                continue;
            }

            var closest = result is null ? "did not wake" : string.Join(", ", result.Candidates.Take(2).Select(c => $"{c.Name} {c.Distance:0.00}"));
            Console.WriteLine($"{jobs[id].track} | {text} | {(result?.Track is null ? "" : "WRONG ")}{closest}");
        }

        return 0;
    }

    public static int Tracks(string namesFolder, string[] heardFiles)
    {
        var matcher = Matcher(namesFolder);
        foreach (var file in heardFiles)
        {
            int right = 0, wrong = 0, first = 0, silent = 0;
            var heard = Read(file).ToArray();
            foreach (var (name, text) in heard)
            {
                var result = matcher.Find(text);
                _ = result.Track is null ? silent++ : Same(result.Track.Id, name) ? right++ : wrong++;
                first += result.Candidates.Count > 0 && Same(result.Candidates[0].Track.Id, name) ? 1 : 0;
            }

            Console.WriteLine($"{Path.GetFileNameWithoutExtension(file),-16} tracks as speech: right {(double)right / heard.Length:0.0%}, wrong {(double)wrong / heard.Length:0.0%}, silent {(double)silent / heard.Length:0.0%}, best guess right {(double)first / heard.Length:0.0%} of {heard.Length}");
            foreach (var (phrase, spellings) in Phrases)
            {
                Console.WriteLine($"   the bot's own sounds that would wake '{phrase}': " + string.Join(", ", new[] { 0.15, 0.26, 0.38 }.Select(limit =>
                {
                    var wake = new WakePhrase(spellings, limit);
                    var hits = heard.Where(h => wake.Remove(h.Text) is not null).ToArray();
                    return $"limit {limit:0.00}: {hits.Length}" + (hits.Length is > 0 and < 4 ? $" ({string.Join("; ", hits.Select(h => h.Text[..Math.Min(40, h.Text.Length)]))})" : "");
                })));
            }
        }

        return 0;
    }

    internal static TrackMatcher Matcher(string folder) =>
        new(Directory.GetFiles(folder).Select(f => Path.GetFileNameWithoutExtension(f)!).Select(n => new SpokenTrack(n, [n])));

    internal static bool Same(string a, string b) => SpokenText.Key(SpokenText.Words(a)) == SpokenText.Key(SpokenText.Words(b));

    private static IEnumerable<(string Id, string Text)> Read(string file) =>
        File.ReadAllLines(file).Select(line => line.Split('\t', 2)).Where(p => p.Length == 2).Select(p => (p[0], p[1]));
}
