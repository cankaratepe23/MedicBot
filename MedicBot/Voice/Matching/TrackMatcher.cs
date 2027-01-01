namespace MedicBot.Voice.Matching;

/// <param name="Names">The name and the aliases.</param>
public sealed record SpokenTrack(string Id, IReadOnlyList<string> Names);

/// <param name="Distance">0 is a perfect match, 1 has nothing in common.</param>
public sealed record MatchCandidate(SpokenTrack Track, string Name, double Distance);

/// <param name="Track">Null if nothing fits well enough, or if two different tracks fit equally well.</param>
/// <param name="IsCertain">It fits perfectly, and more words could not make it another track. No need to wait for more.</param>
public sealed record MatchResult(SpokenTrack? Track, IReadOnlyList<MatchCandidate> Candidates, bool IsCertain);

public sealed class MatchOptions
{
    /// <summary>The share of letters that may be wrong.</summary>
    public double MaxDistance { get; init; } = 0.35;

    /// <summary>How much better the best track must be than the next one, unless they are versions of each other.</summary>
    public double MinLead { get; init; } = 0.10;

    /// <summary>
    ///     Names up to this many letters may have only one wrong letter, and names up to half as long none. Short names are
    ///     close to too many words.
    /// </summary>
    public int ShortName { get; init; } = 6;

    /// <summary>Added when only the beginning of a name was said, so a track that was said completely wins.</summary>
    public double BeginningPenalty { get; init; } = 0.03;
}

/// <summary>Finds the track that was said, or decides that none was. Immutable: make a new one when tracks change.</summary>
/// <remarks>
///     The search for typed commands does not fit here. It always returns something, and plays a random track for an empty text.
/// </remarks>
public sealed class TrackMatcher
{
    // Two names this close are versions of the same joke, like "bruh" and "bruh 2". Then the better one is played.
    private const double VersionDistance = 0.25;

    private static readonly HashSet<string> CommandWords = ["çal", "oynat", "aç", "play"];

    private readonly Entry[] _entries;
    private readonly MatchOptions _options;
    private readonly int _longestName;

    public TrackMatcher(IEnumerable<SpokenTrack> tracks, MatchOptions? options = null)
    {
        _options = options ?? new MatchOptions();
        _entries = tracks.SelectMany(track => track.Names.Select(name => Entry.Create(track, name)))
            .Where(entry => entry.Key.Length > 0).ToArray();
        _longestName = _entries.Length == 0 ? 0 : _entries.Max(entry => entry.Key.Length);
    }

    public MatchResult Find(string heard) => Find(SpokenText.Words(heard));

    public MatchResult Find(IReadOnlyList<string> words) => Find([words]);

    /// <param name="alternatives">Different ways to read the same speech. The one that fits a track best counts.</param>
    public MatchResult Find(IReadOnlyList<IReadOnlyList<string>> alternatives)
    {
        var candidates = alternatives.SelectMany(SearchWithoutCommand).GroupBy(c => c.Track.Id)
            .Select(group => group.MinBy(c => c.Distance)!).OrderBy(c => c.Distance).ThenBy(c => c.Name.Length).Take(10).ToArray();
        var track = Decide(candidates);
        var isCertain = track is not null && candidates[0].Distance == 0 && !IsBeginningOfLongerName(candidates[0].Name);
        return new MatchResult(track, candidates, isCertain);
    }

    private List<MatchCandidate> SearchWithoutCommand(IReadOnlyList<string> words)
    {
        // "hoppala çal" means "hoppala". But "çal" can also be part of a name, so try both.
        var best = Search(words);
        var start = words.Count > 1 && CommandWords.Contains(words[0]) ? 1 : 0;
        var end = words.Count - start > 1 && CommandWords.Contains(words[^1]) ? words.Count - 1 : words.Count;
        if (start > 0 || end < words.Count)
        {
            best.AddRange(Search(words.Skip(start).Take(end - start).ToArray()));
        }

        return best;
    }

    private bool IsBeginningOfLongerName(string name)
    {
        var key = SpokenText.Key(SpokenText.Words(name));
        return _entries.Any(entry => entry.Key.Length > key.Length && entry.Key.StartsWith(key, StringComparison.Ordinal));
    }

    private SpokenTrack? Decide(MatchCandidate[] candidates)
    {
        if (candidates.Length == 0 || candidates[0].Distance > _options.MaxDistance)
        {
            return null;
        }

        var best = candidates[0];
        var isUnclear = best.Distance > 0 && candidates.Skip(1)
            .TakeWhile(other => other.Distance - best.Distance < _options.MinLead)
            .Any(other => !AreVersions(best.Name, other.Name));
        return isUnclear ? null : best.Track;
    }

    private static bool AreVersions(string first, string second)
    {
        string a = SpokenText.Key(SpokenText.Words(first)), b = SpokenText.Key(SpokenText.Words(second));
        return a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal) ||
               EditDistance.Between(a, b) <= VersionDistance * Math.Max(a.Length, b.Length);
    }

    private List<MatchCandidate> Search(IReadOnlyList<string> words)
    {
        var heard = SpokenText.Key(words);
        var found = new List<MatchCandidate>();
        if (heard.Length == 0)
        {
            return found;
        }

        var distances = new int[_longestName + 1];
        foreach (var entry in _entries)
        {
            EditDistance.ToBeginnings(heard, entry.Key, distances);
            var errors = distances[entry.Key.Length];
            var distance = (double)errors / Math.Max(heard.Length, entry.Key.Length);
            if (entry.Key.Length <= _options.ShortName && errors > (entry.Key.Length <= _options.ShortName / 2 ? 0 : 1))
            {
                distance = 1;
            }

            // People say the beginning of a long name. One word is not enough for that: too many names begin with it.
            if (words.Count >= 2)
            {
                foreach (var end in entry.WordEnds)
                {
                    if (end > _options.ShortName)
                    {
                        distance = Math.Min(distance, (double)distances[end] / Math.Max(heard.Length, end) + _options.BeginningPenalty);
                    }
                }
            }

            if (distance < 1)
            {
                found.Add(new MatchCandidate(entry.Track, entry.Name, distance));
            }
        }

        return found;
    }

    /// <param name="WordEnds">Where each word ends in the key, without the last one.</param>
    private sealed record Entry(SpokenTrack Track, string Name, string Key, int[] WordEnds)
    {
        public static Entry Create(SpokenTrack track, string name)
        {
            var keys = SpokenText.Words(name).Select(SpokenText.Key).ToArray();
            var ends = new List<int>();
            var length = 0;
            foreach (var key in keys.SkipLast(1))
            {
                ends.Add(length += key.Length);
            }

            // The beginning counts only from the second word on.
            return new Entry(track, name, string.Concat(keys), ends.Skip(1).ToArray());
        }
    }
}
