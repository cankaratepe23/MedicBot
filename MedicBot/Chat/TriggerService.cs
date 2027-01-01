using System.Globalization;
using System.Text;
using DSharpPlus;
using DSharpPlus.Entities;
using MedicBot.Manager;
using MedicBot.Model;
using MedicBot.Repository;
using Serilog;

namespace MedicBot.Chat;

/// <summary>Answers ordinary messages that contain a phrase which somebody set up with the trigger command.</summary>
public class TriggerService(DiscordClient client, IChatSettingsRepository settings, IAudioManager audioManager, TimeProvider timeProvider)
{
    private const string PlayPrefix = "play:";
    private const int MinPhraseLength = 3, MaxPhraseLength = 100, MaxPhrases = 50, MaxReplyLength = 500, MaxReplies = 20;
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private readonly Cooldown<(ulong Channel, string Phrase)> _phrases = new(TimeSpan.FromSeconds(30), timeProvider);

    public async Task<ChatTrigger[]> ListAsync(ulong guildId) => (await settings.GetAsync(guildId)).Triggers;

    /// <exception cref="ArgumentException">With a message for the person, if this can't be added.</exception>
    public async Task AddAsync(ulong guildId, string phrase, string reply)
    {
        phrase = Clean(phrase);
        reply = reply.Trim();
        if (phrase.Length < MinPhraseLength || phrase.Length > MaxPhraseLength)
        {
            throw new ArgumentException($"The phrase needs {MinPhraseLength} to {MaxPhraseLength} characters.");
        }

        if (reply.Length is 0 or > MaxReplyLength)
        {
            throw new ArgumentException($"The reply needs 1 to {MaxReplyLength} characters.");
        }

        if (TrackOf(reply) is { Length: 0 })
        {
            throw new ArgumentException("Write the name of a track after `play:`.");
        }

        await settings.ChangeAsync(guildId, old =>
        {
            var existing = Array.FindIndex(old.Triggers, t => IsSame(t.Phrase, phrase));
            if (existing < 0)
            {
                return old.Triggers.Length < MaxPhrases
                    ? old with { Triggers = [..old.Triggers, new ChatTrigger { Phrase = phrase, Replies = [reply] }] }
                    : throw new ArgumentException($"There can be {MaxPhrases} phrases in a server. Remove one first.");
            }

            var trigger = old.Triggers[existing];
            if (trigger.Replies.Contains(reply))
            {
                throw new ArgumentException("This phrase already has this reply.");
            }

            if (trigger.Replies.Length >= MaxReplies)
            {
                throw new ArgumentException($"A phrase can have {MaxReplies} replies.");
            }

            var triggers = old.Triggers.ToArray();
            triggers[existing] = trigger with { Replies = [..trigger.Replies, reply] };
            return old with { Triggers = triggers };
        });
    }

    /// <exception cref="ArgumentException">With a message for the person, if there is no such phrase.</exception>
    public Task RemoveAsync(ulong guildId, string phrase)
    {
        phrase = Clean(phrase);
        return settings.ChangeAsync(guildId, old =>
        {
            var left = old.Triggers.Where(t => !IsSame(t.Phrase, phrase)).ToArray();
            return left.Length < old.Triggers.Length
                ? old with { Triggers = left }
                : throw new ArgumentException("There is no such phrase. `*trigger list` shows all of them.");
        });
    }

    public async Task HandleAsync(DiscordMessage message, DiscordGuild guild, DiscordMember member)
    {
        if (await settings.GetIfKnownAsync(guild.Id) is not { Triggers: { Length: > 0 } triggers })
        {
            return;
        }

        var text = new AnyCase(Clean(message.Content));
        var canPlay = guild.Channels.Values.Any(c => c.Type == DiscordChannelType.Voice && c.Users.Any(u => u.Id == client.CurrentUser.Id));
        // The longest phrase fits best. Only one answer per message.
        foreach (var trigger in triggers.Where(t => Contains(text, t.Phrase)).OrderByDescending(t => t.Phrase.Length))
        {
            var replies = trigger.Replies.Where(r => canPlay || TrackOf(r) is null).ToArray();
            if (replies.Length == 0 || !_phrases.TryUse((message.ChannelId, trigger.Phrase)))
            {
                continue;
            }

            var reply = replies[Random.Shared.Next(replies.Length)];
            if (TrackOf(reply) is { } track)
            {
                await PlayAsync(track, guild, member);
            }
            else
            {
                await message.RespondQuietlyAsync(reply);
            }

            return;
        }
    }

    private async Task PlayAsync(string track, DiscordGuild guild, DiscordMember member)
    {
        try
        {
            await audioManager.PlayAsync(track, guild, member);
        }
        catch (Exception e)
        {
            // Nobody asked for a sound, so nobody wants to read why there is none.
            Log.Information("A trigger could not play {Track} for {Member}: {Reason}", track, member, e.InnerException?.Message ?? e.Message);
        }
    }

    /// <summary>The track of a reply that plays one, or null for a normal reply.</summary>
    private static string? TrackOf(string reply)
    {
        return reply.StartsWith(PlayPrefix, StringComparison.OrdinalIgnoreCase) ? reply[PlayPrefix.Length..].Trim() : null;
    }

    #region Comparing

    private static string Clean(string text)
    {
        return string.Join(' ', text.Normalize(NormalizationForm.FormC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    ///     A text in both ways to lower-case, compared letter by letter: a capital I is an ı in "ISPARTA", but an i in "HI",
    ///     and "GOOD NIGHT IŞIL" has both. Small i and ı stay different letters.
    /// </summary>
    private readonly record struct AnyCase(string Text)
    {
        private readonly string _turkish = Text.ToLower(Turkish), _invariant = Text.ToLowerInvariant();

        public bool HasAt(int start, AnyCase other)
        {
            for (var i = 0; i < other.Text.Length; i++)
            {
                if (_turkish[start + i] != other._turkish[i] && _invariant[start + i] != other._invariant[i])
                {
                    return false;
                }
            }

            return true;
        }
    }

    private static bool IsSame(string a, string b) => a.Length == b.Length && new AnyCase(a).HasAt(0, new AnyCase(b));

    private static bool Contains(AnyCase message, string wanted)
    {
        var phrase = new AnyCase(wanted);
        var text = message.Text;
        for (var start = 0; start + wanted.Length <= text.Length; start++)
        {
            var end = start + wanted.Length;
            if (message.HasAt(start, phrase) && (start == 0 || !IsInsideWord(text[start - 1], text[start])) && (end == text.Length || !IsInsideWord(text[end - 1], text[end])))
            {
                return true;
            }
        }

        return false;
    }

    // Phrases can also start or end with a sign or an emoji, which has no word around it.
    private static bool IsInsideWord(char left, char right) => char.IsLetterOrDigit(left) && char.IsLetterOrDigit(right);

    #endregion
}
