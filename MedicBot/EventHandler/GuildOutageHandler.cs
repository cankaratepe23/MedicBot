using System.Collections.Concurrent;
using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;

namespace MedicBot.EventHandler;

/// <summary>Forgets who is in voice when a server goes down.</summary>
/// <remarks>
///     When the server is back, Discord sends everybody who is in voice, but DSharpPlus only adds them to those it knew
///     before. People who left meanwhile would stay in the channel forever.
/// </remarks>
public sealed class GuildOutageHandler : IEventHandler<GuildUnavailableEventArgs>
{
    public Task HandleEventAsync(DiscordClient sender, GuildUnavailableEventArgs eventArgs)
    {
        // DSharpPlus has no method for this. The guild of the event is not the one in the cache.
        if (sender.Guilds.TryGetValue(eventArgs.Guild.Id, out var guild) && guild.IsUnavailable &&
            guild.VoiceStates is ConcurrentDictionary<ulong, DiscordVoiceState> voiceStates)
        {
            voiceStates.Clear();
        }

        return Task.CompletedTask;
    }
}
