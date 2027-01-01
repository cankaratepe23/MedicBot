using MedicBot.Voice.Matching;

namespace MedicBot.Voice;

/// <param name="Words">What was said after the wake phrase. Personal: never log or store it.</param>
public sealed record VoiceCommand(ulong GuildId, ulong UserId, string Words, MatchResult Match);

/// <summary>
///     Decides when a person has finished a command. Speech arrives in pieces, cut at every short pause, so "hey medic",
///     "büyük balık" and "o benim işte" can be three pieces of one command. Not thread-safe.
/// </summary>
public sealed class VoiceCommandDetector(WakePhrase wakePhrase)
{
    /// <summary>After the last piece. Long enough to hear that the person goes on speaking.</summary>
    public static readonly TimeSpan WaitForMore = TimeSpan.FromMilliseconds(500);

    /// <summary>How long a person can think after saying only the wake phrase.</summary>
    public static readonly TimeSpan WaitForName = TimeSpan.FromSeconds(4);

    /// <summary>The same when it may not have been the wake phrase.</summary>
    public static readonly TimeSpan WaitForNameIfUnsure = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan LongestPiece = TimeSpan.FromSeconds(10);
    private const int MaxPieces = 5;

    private readonly Dictionary<(ulong Guild, ulong User), Listening> _people = [];

    // Pieces that have started, but whose text has not come yet. The next piece can start before the text of the last one
    // comes, so this is a number.
    private readonly Dictionary<(ulong Guild, ulong User), (int Count, DateTime Since)> _open = [];

    public void SpeechStarted(ulong guildId, ulong userId, DateTime now)
    {
        var key = (guildId, userId);
        _open[key] = (_open.GetValueOrDefault(key).Count + 1, now);
    }

    /// <summary>The person does not want to be heard any more.</summary>
    public void Forget(ulong guildId, ulong userId)
    {
        _people.Remove((guildId, userId));
        _open.Remove((guildId, userId));
    }

    /// <summary>The listener left this server, or all servers.</summary>
    public void Forget(ulong? guildId = null)
    {
        foreach (var (guild, user) in _people.Keys.Union(_open.Keys).Where(key => guildId is null || key.Guild == guildId).ToArray())
        {
            Forget(guild, user);
        }
    }

    /// <summary>Returns the command if it is already clear. Otherwise <see cref="Finished" /> returns it a little later.</summary>
    public VoiceCommand? SpeechHeard(ulong guildId, ulong userId, string text, TrackMatcher matcher, DateTime now)
    {
        var key = (guildId, userId);
        if (_open.Remove(key, out var open) && open.Count > 1)
        {
            _open[key] = open with { Count = open.Count - 1 };
        }

        var words = SpokenText.Words(text);
        var afterPhrase = wakePhrase.Remove(text);
        if (_people.TryGetValue(key, out var known) && (afterPhrase is null || BelongsTo(known, words, matcher)))
        {
            known.LastHeard = now;
            if (words.Length > 0)
            {
                known.More.Add(words);
            }
        }
        else if (afterPhrase is not null)
        {
            // Also when the person is already being listened to: they started again.
            _people[key] = new Listening { Start = afterPhrase.Rest, WaitForName = afterPhrase.IsSure ? WaitForName : WaitForNameIfUnsure, LastHeard = now };
        }

        if (!_people.TryGetValue(key, out var person) || person.IsWaitingForName)
        {
            return null;
        }

        var match = matcher.Find(person.Alternatives(person.More.Count));
        if (!match.IsCertain)
        {
            if (person.More.Count < MaxPieces)
            {
                return null;
            }

            match = FindBest(person, matcher);
        }

        _people.Remove(key);
        return new VoiceCommand(guildId, userId, person.Words, match);
    }

    // Part of a track name can sound like the wake phrase. Then it is not a new command.
    private static bool BelongsTo(Listening person, string[] words, TrackMatcher matcher) =>
        matcher.Find(person.Start.Select(start => (IReadOnlyList<string>)[..start, ..person.More.SelectMany(more => more), ..words]).ToArray()).Track is not null;

    // The person may have gone on talking about something else, so try without the last pieces too.
    private static MatchResult FindBest(Listening person, TrackMatcher matcher)
    {
        var match = matcher.Find(person.Alternatives(person.More.Count));
        for (var count = person.More.Count - 1; match.Track is null && count >= 0; count--)
        {
            var shorter = matcher.Find(person.Alternatives(count));
            match = shorter.Track is null ? match : shorter;
        }

        return match;
    }

    /// <summary>Call this about ten times per second. Returns the commands that are complete, also those without a track.</summary>
    /// <param name="matcherOf">The tracks of a server.</param>
    public IReadOnlyList<VoiceCommand> Finished(Func<ulong, TrackMatcher> matcherOf, DateTime now)
    {
        if (_people.Count == 0)
        {
            return [];
        }

        var finished = new List<VoiceCommand>();
        foreach (var (key, person) in _people.ToArray())
        {
            if (_open.TryGetValue(key, out var open) && now - open.Since < LongestPiece)
            {
                continue;
            }

            var silence = now - person.LastHeard;
            if (silence < (person.IsWaitingForName ? person.WaitForName : WaitForMore))
            {
                continue;
            }

            var match = person.IsWaitingForName ? null : FindBest(person, matcherOf(key.Guild));
            if (match?.Track is null && person.MayWaitForName)
            {
                // Perhaps only the phrase was said, so there is no command to report.
                if (silence >= person.WaitForName)
                {
                    _people.Remove(key);
                }

                continue;
            }

            _people.Remove(key);
            finished.Add(new VoiceCommand(key.Guild, key.User, person.Words, match!));
        }

        return finished;
    }

    private sealed class Listening
    {
        /// <summary>The words after the wake phrase in the same piece, in one or two readings.</summary>
        public required IReadOnlyList<IReadOnlyList<string>> Start { get; init; }

        public required TimeSpan WaitForName { get; init; }

        public List<string[]> More { get; } = [];

        public DateTime LastHeard { get; set; }

        public bool IsWaitingForName => More.Count == 0 && Start.All(words => words.Count == 0);

        /// <summary>One way to read it is that only the phrase was said.</summary>
        public bool MayWaitForName => More.Count == 0 && Start.Any(words => words.Count == 0);

        public string Words => string.Join(' ', Start.MaxBy(words => words.Count)!.Concat(More.SelectMany(words => words)));

        public IReadOnlyList<IReadOnlyList<string>> Alternatives(int pieces) =>
            Start.Select(words => (IReadOnlyList<string>)[..words, ..More.Take(pieces).SelectMany(more => more)]).ToArray();
    }
}
