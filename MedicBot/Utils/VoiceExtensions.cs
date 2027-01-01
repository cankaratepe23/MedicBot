using DSharpPlus.Entities;
using MedicBot.Model;

namespace MedicBot.Utils;

public static class VoiceExtensions
{
    public static bool HasUser(this DiscordChannel channel, ulong userId)
    {
        return channel.Guild.VoiceStates.TryGetValue(userId, out var state) && state.ChannelId == channel.Id;
    }

    /// <summary>Somebody the bot does not know counts as a person, so it never walks out on one.</summary>
    public static bool HasPeople(this DiscordChannel channel)
    {
        return channel.Guild.VoiceStates.Values.Any(state => state.ChannelId == channel.Id &&
                                                             !(channel.Guild.Members.TryGetValue(state.UserId, out var member) && member.IsBot));
    }

    /// <summary>Most servers may only play global tracks.</summary>
    public static bool IsAllowedIn(this AudioTrack track, DiscordGuild guild)
    {
        return track.IsGlobal || Constants.WhitelistedGuilds.Contains(guild.Id);
    }
}
