using System.Text;
using DSharpPlus;
using DSharpPlus.CommandsNext;
using DSharpPlus.Entities;
using MedicBot.Exceptions;
using MedicBot.Model;
using MedicBot.Repository;
using Serilog;

namespace MedicBot.Utils;

public static class Extensions
{
    public static async Task RespondThumbsUpAsync(this DiscordMessage message)
    {
        await message.CreateReactionAsync(DiscordEmoji.FromUnicode(Constants.ThumbsUpUnicode));
    }

    /// <summary>For texts with something in them that a person typed: it must not notify anyone.</summary>
    public static async Task RespondWithoutPingAsync(this CommandContext ctx, string text)
    {
        await ctx.RespondAsync(new DiscordMessageBuilder().WithContent(text).WithAllowedMentions(Mentions.None));
    }

    /// <summary>
    ///     Downloads a file, and stops when it gets larger than <see cref="Constants.MaxDownloadBytes" />, or takes
    ///     longer than two minutes, so that a wrong or hostile link can't fill the disk or hang forever.
    /// </summary>
    public static async Task DownloadAsync(this HttpClient client, string url, Stream target)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            await DownloadAsync(client, url, target, timeout.Token);
        }
        catch (OperationCanceledException e)
        {
            throw new TimeoutException("The download took too long.", e);
        }
    }

    private static async Task DownloadAsync(HttpClient client, string url, Stream target, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[81920];
        var total = response.Content.Headers.ContentLength ?? 0;
        for (long received = 0; total <= Constants.MaxDownloadBytes;)
        {
            var count = await source.ReadAsync(buffer, cancellationToken);
            if (count == 0)
            {
                return;
            }

            received += count;
            total = Math.Max(total, received);
            if (total <= Constants.MaxDownloadBytes)
            {
                await target.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
            }
        }

        throw new ArgumentException($"The file is too large. The limit is {Constants.MaxDownloadBytes / 1024 / 1024} MB.");
    }

    /// <summary>
    ///     Checks whether the given string contains any of the invalid characters listed in the Constants store.
    /// </summary>
    /// <returns>True, for strings that don't contain any invalid characters.</returns>
    public static bool IsValidFileName(this string stringToCheck)
    {
        // "." and ".." are folders, not file names.
        return stringToCheck is not ("." or "..") && !stringToCheck.Any(Constants.InvalidFileNameChars.Contains);
    }

    public static DiscordChannel? VoiceChannelWithMostNonBotUsers(
        this IReadOnlyDictionary<ulong, DiscordChannel> channels)
    {
        return channels.Values
            .Where(c => c.Type == DiscordChannelType.Voice)
            .OrderByDescending(c => c.Users.Count(u => !u.IsBot))
            .FirstOrDefault();
    }

    public static DiscordAttachment GetFirstAttachment(this DiscordMessage message)
    {
        if (message.Attachments.Count == 0 || message.Attachments[0] == null)
        {
            Log.Warning("No attachments found in {Message}", message);
            throw new AttachmentMissingException(
                "The message you sent has no attachment. This command requires an attachment.");
        }

        if (message.Attachments.Count > 1)
        {
            Log.Information("Ignoring multiple attachments sent to add command");
        }

        return message.Attachments[0];
    }

    /// <summary>
    ///     Finds a guild with the given guildId. Wraps Client.Guilds.TryGetValue() with logging and exception
    ///     that will be thrown if the guild cannot be found.
    /// </summary>
    /// <param name="client">The discord client to use.</param>
    /// <param name="guildId">The guild ID to search for.</param>
    /// <returns>The Guild object with the given ID.</returns>
    /// <exception cref="Exception">Exception with user-friendly message stating the guild cannot be found.</exception>
    public static DiscordGuild FindGuild(this DiscordClient client, ulong guildId)
    {
        var guildExists = client.Guilds.TryGetValue(guildId, out var guild);
        if (guildExists && guild is not null)
        {
            return guild;
        }

        Log.Warning("Guild with ID: {Id} not found", guildId);
        throw new Exception($"Guild with ID: {guildId} not found");
    }

    public static IEnumerable<DiscordMember> GetNonBotUsers(this DiscordChannel channel)
    {
        return channel.Users.Where(member => !member.IsBot);
    }

    public static int CountNonBotUsers(this DiscordChannel channel)
    {
        return channel.Users.Count(member => !member.IsBot);
    }

    public static bool IsPrivateChatWithOwner(this CommandContext ctx)
    {
        return ctx.Channel.IsPrivate && ctx.Message.Author?.Id == Constants.OwnerId;
    }

    public static AudioTrackDto ToDto(this AudioTrack audioTrack)
    {
        return new AudioTrackDto
        {
            Id = audioTrack.Id.ToString(),
            Name = audioTrack.Name,
            Aliases = audioTrack.Aliases ?? [],
            Tags = audioTrack.Tags ?? [],
            IsGlobal = audioTrack.IsGlobal
        };
    }

    public static AudioTrackDto Enrich(this AudioTrackDto audioTrackDto, bool isFavorite, bool canEdit, bool canDelete)
    {
        audioTrackDto.IsFavorite = isFavorite;
        audioTrackDto.CanEdit = canEdit;
        audioTrackDto.CanDelete = canDelete;
        return audioTrackDto;
    }

    public static string ToPrettyString(this TimeSpan span)
    {

        if (span == TimeSpan.Zero) return "0 seconds";

        var sb = new StringBuilder();
        if (span.Days > 0)
            sb.AppendFormat("{0} day{1} ", span.Days, span.Days > 1 ? "s" : String.Empty);
        if (span.Hours > 0)
            sb.AppendFormat("{0} hour{1} ", span.Hours, span.Hours > 1 ? "s" : String.Empty);
        if (span.Minutes > 0)
            sb.AppendFormat("{0} minute{1} ", span.Minutes, span.Minutes > 1 ? "s" : String.Empty);
        if (span.Seconds > 0)
            sb.AppendFormat("{0} second{1}", span.Seconds, span.Seconds > 1 ? "s" : String.Empty);

        return sb.ToString().Trim();
    }

    public static string ToHttpDate(this DateTimeOffset dateTime)
    {
        return dateTime.ToString("r");
    }

    public static int CalculateAndDecreasePrice(this AudioTrack audioTrack, ISettingsRepository settingsRepository)
    {
        var basePrice = settingsRepository.GetValue<int>(Constants.DefaultScore);
        if (audioTrack.LastPriceUpdateAt != null)
        {
            var roundedMinutesSinceLastPriceUpdate = (int)(DateTime.UtcNow - audioTrack.LastPriceUpdateAt).Value.TotalMinutes;
            if (roundedMinutesSinceLastPriceUpdate > 0)
            {
                var priceDecreasePerMinute = settingsRepository.GetValue<int>(Constants.PriceDecreasePerMinute);
                var priceDecrease = roundedMinutesSinceLastPriceUpdate * priceDecreasePerMinute;

                if (audioTrack.Price - priceDecrease < 0)
                {
                    audioTrack.Price = 0;
                }
                else
                {
                    audioTrack.Price -= priceDecrease;
                }

                audioTrack.LastPriceUpdateAt = DateTime.UtcNow;
            }
        }
        var effectivePrice = audioTrack.Price + basePrice;
        return effectivePrice;
    }

    public static void CalculateAndIncreasePrice(this AudioTrack audioTrack, ISettingsRepository settingsRepository)
    {
        var priceIncreasePerUse = settingsRepository.GetValue<int>(Constants.PriceIncreasePerUse);
        var priceMaximum = settingsRepository.GetValue<int>(Constants.PriceMaximum);
        if (audioTrack.Price + priceIncreasePerUse > priceMaximum)
        {
            audioTrack.Price = priceMaximum;
        }
        else
        {
            audioTrack.Price += priceIncreasePerUse;
        }
        audioTrack.LastPriceUpdateAt = DateTime.UtcNow;
    }

    public static int CalculateAndSetPrice(this AudioTrack audioTrack, ISettingsRepository settingsRepository)
    {
        var effectivePrice = audioTrack.CalculateAndDecreasePrice(settingsRepository);
        audioTrack.CalculateAndIncreasePrice(settingsRepository);
        return effectivePrice;
    }
}