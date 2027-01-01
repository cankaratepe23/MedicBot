using System.Diagnostics;
using System.Text;
using MedicBot.Voice.Matching;

namespace MedicBot.VoiceLab;

/// <summary>Random letter errors, not real speech. Good for comparing rules, not for predicting how well it works.</summary>
internal static class MatchingSimulation
{
    private const string Letters = "abcçdefgğhıijklmnoöprsştuüvyz";

    public static int Run(string folder)
    {
        var tracks = Directory.GetFiles(folder).Select(Path.GetFileNameWithoutExtension)
            .Select(name => new SpokenTrack(name!, [name!])).ToArray();
        Console.WriteLine($"{tracks.Length} names");
        Console.WriteLine("limit lead | damaged words | right  wrong  silent | wrong sound for a name that is not in the list | beginning only: right wrong");
        foreach (var (limit, lead) in new[] { (0.35, 0.10), (0.30, 0.10), (0.25, 0.10), (0.35, 0.05) })
        {
            foreach (var damage in new[] { 0, 0.15, 0.3, 0.5 })
            {
                var random = new Random(7);
                var options = new MatchOptions { MaxDistance = limit, MinLead = lead };
                var matcher = new TrackMatcher(tracks, options);
                int right = 0, wrong = 0, silent = 0, falsePlay = 0, startRight = 0, startWrong = 0, starts = 0;
                var sample = tracks.OrderBy(_ => random.Next()).Take(300).ToArray();
                var clock = Stopwatch.StartNew();
                foreach (var track in sample)
                {
                    var words = SpokenText.Words(track.Id);
                    var heard = Damage(words, damage, random);
                    var result = matcher.Find(heard);
                    _ = result.Track is null ? silent++ : result.Track == track || SameWords(result.Track, track) ? right++ : wrong++;
                    if (words.Length >= 5)
                    {
                        starts++;
                        var start = matcher.Find(Damage(words.Take(3).ToArray(), damage, random)).Track;
                        _ = start == track ? startRight++ : start is null ? 0 : startWrong++;
                    }
                }

                var perSearch = clock.Elapsed.TotalMilliseconds / (sample.Length + starts);
                foreach (var track in sample.Take(100))
                {
                    var without = new TrackMatcher(tracks.Where(t => t != track), options);
                    falsePlay += without.Find(Damage(SpokenText.Words(track.Id), damage, random)).Track is null ? 0 : 1;
                }

                var n = (double)sample.Length;
                Console.WriteLine($"{limit:0.00}  {lead:0.00} | {damage,12:0%}  | {right / n,6:0.0%} {wrong / n,6:0.0%} {silent / n,6:0.0%} | {falsePlay,3}%   | {(double)startRight / starts,6:0.0%} {(double)startWrong / starts,6:0.0%} | {perSearch:0.0} ms each");
            }
        }

        foreach (var phrases in new[] { new[] { "hey medic", "hey medik" }, ["medic", "medik"], ["medicbot", "medikbot"] })
        {
            var wake = new WakePhrase(phrases);
            var hits = tracks.Where(t => wake.Remove(t.Id) is not null).Select(t => t.Id).ToArray();
            Console.WriteLine($"Names that contain the wake phrase '{phrases[0]}' at the beginning: {hits.Length} {string.Join(" | ", hits.Take(5))}");
        }

        return 0;
    }

    private static bool SameWords(SpokenTrack a, SpokenTrack b) =>
        SpokenText.Key(SpokenText.Words(a.Id)) == SpokenText.Key(SpokenText.Words(b.Id));

    private static string Damage(string[] words, double share, Random random)
    {
        var result = new List<string>();
        foreach (var word in words)
        {
            if (random.NextDouble() >= share)
            {
                result.Add(word);
                continue;
            }

            if (random.NextDouble() < 0.2)
            {
                continue;
            }

            var damaged = new StringBuilder();
            foreach (var letter in word)
            {
                var x = random.NextDouble();
                damaged.Append(x < 0.12 ? "" : x < 0.34 ? Letters[random.Next(Letters.Length)] : x < 0.42 ? $"{letter}{Letters[random.Next(Letters.Length)]}" : letter);
            }

            result.Add(damaged.ToString());
        }

        return string.Join(' ', result);
    }
}
