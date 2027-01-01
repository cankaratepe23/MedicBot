namespace MedicBot.Voice.Matching;

/// <param name="Rest">
///     The words after the phrase, which can be none. There can be two answers, because the recognizer sometimes joins the
///     phrase and the name: "heymedikdota", or "heyme dikalet".
/// </param>
/// <param name="IsSure">False for a word like "değmedik": it can be a badly recognized phrase, but also just that word.</param>
public sealed record WakeResult(IReadOnlyList<IReadOnlyList<string>> Rest, bool IsSure);

/// <summary>Finds the wake phrase at the beginning of what was said, and returns the words after it.</summary>
public sealed class WakePhrase
{
    private readonly string[] _keys;
    private readonly int _maxWords;
    private readonly double _maxDistance;

    // A beginning this different from the phrase's own is not clear: "gelmedi" and "demedik" are close to "hey medic" too.
    private const int BeginningLength = 3;
    private const double StricterDistance = 0.26;

    /// <param name="phrases">The phrase, and other spellings that the recognizer makes of it.</param>
    /// <param name="maxDistance">The share of letters that may be wrong.</param>
    public WakePhrase(IEnumerable<string> phrases, double maxDistance = 0.38)
    {
        var words = phrases.Select(SpokenText.Words).Where(p => p.Length > 0).ToArray();
        _keys = words.Select(SpokenText.Key).Distinct().ToArray();
        _maxWords = words.Length == 0 ? 0 : words.Max(p => p.Length) + 1;
        _maxDistance = maxDistance;
    }

    /// <summary>
    ///     Returns the words after the phrase, or null if the phrase was not said. Up to <paramref name="maxWordsBefore" />
    ///     words may come before it, like "ya hey medic ...".
    /// </summary>
    public WakeResult? Remove(string heard, int maxWordsBefore = 1)
    {
        var words = SpokenText.Words(heard);
        var byWords = ByWords(words, maxWordsBefore);
        var byLetters = ByLetters(words);
        return (byWords, byLetters) switch
        {
            (null, null) => null,
            ({ } found, null) => new WakeResult([found.Words], found.IsSure),
            (null, { } found) => new WakeResult([found.Words], found.IsSure),
            ({ } first, { } second) => new WakeResult(first.Words.SequenceEqual(second.Words) ? [first.Words] : [first.Words, second.Words], first.IsSure || second.IsSure)
        };
    }

    private (string[] Words, bool IsSure)? ByWords(string[] words, int maxWordsBefore)
    {
        (double Distance, int End, bool IsSure)? best = null;
        for (var start = 0; start <= maxWordsBefore && start < words.Length; start++)
        {
            for (var count = 1; count <= _maxWords && start + count <= words.Length; count++)
            {
                var said = SpokenText.Key(words.Skip(start).Take(count));
                foreach (var key in _keys)
                {
                    var distance = (double)EditDistance.Between(said, key) / Math.Max(said.Length, key.Length);
                    var hasName = start == 0 && start + count < words.Length;
                    var (limit, isSure) = LimitFor(said, key, start == 0, hasName);
                    if (distance <= limit && (best is null || distance < best.Value.Distance))
                    {
                        best = (distance, start + count, isSure);
                    }
                }
            }
        }

        return best is null ? null : (words[best.Value.End..], best.Value.IsSure);
    }

    /// <summary>
    ///     How many letters may be wrong. Recognizers often write something else for "hey", like "değmedik hoppala", so that is
    ///     allowed if the name follows at once. But "gelmedi" alone must not make the bot wait for a name, and "gelmedik" not long.
    /// </summary>
    private (double Limit, bool IsSure) LimitFor(string said, string key, bool isFirst, bool hasName)
    {
        var beginning = key[..Math.Min(BeginningLength, key.Length)];
        var distances = new int[Math.Min(said.Length, BeginningLength) + 1];
        EditDistance.ToBeginnings(beginning, said[..(distances.Length - 1)], distances);
        return distances.Min() switch
        {
            0 => (_maxDistance, true),
            _ when hasName => (_maxDistance, true),
            1 => (Math.Min(_maxDistance, StricterDistance), true),
            _ => (isFirst ? Math.Min(_maxDistance, StricterDistance) : -1, false)
        };
    }

    private (string[] Words, bool IsSure)? ByLetters(string[] words)
    {
        var heard = SpokenText.Key(words);
        var distances = new int[heard.Length + 1];
        (double Distance, int End, bool IsSure)? best = null;
        foreach (var key in _keys)
        {
            EditDistance.ToBeginnings(key, heard, distances);
            for (var end = 1; end <= heard.Length; end++)
            {
                // Stricter than for whole words: a cut inside a word fits by chance more often.
                var distance = (double)distances[end] / Math.Max(end, key.Length);
                var (limit, isSure) = LimitFor(heard, key, true, end < heard.Length);
                if (distance <= Math.Min(_maxDistance * 2 / 3, limit) && (best is null || distance < best.Value.Distance))
                {
                    best = (distance, end, isSure);
                }
            }
        }

        if (best is null)
        {
            return null;
        }

        var rest = new List<string>();
        var position = 0;
        foreach (var word in words)
        {
            var key = SpokenText.Key(word);
            var skip = Math.Clamp(best.Value.End - position, 0, key.Length);
            position += key.Length;
            if (skip < key.Length)
            {
                // The key only where a word is cut. Other words keep their Turkish letters.
                rest.Add(skip == 0 ? word : key[skip..]);
            }
        }

        return (rest.ToArray(), best.Value.IsSure);
    }
}
