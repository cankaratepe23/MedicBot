using DSharpPlus;
using Lavalink4NET;
using Lavalink4NET.Players;
using MedicBot.Manager;
using MedicBot.Repository;
using MedicBot.Utils;
using Serilog;

namespace MedicBot.Hosting;

/// <summary>Leaves a voice channel when nobody but bots has been there for some time.</summary>
/// <remarks>
///     Looks every second instead of waiting for events: the bot can end up alone in many ways, also without an event, for
///     example when people leave while it has no connection to Discord.
/// </remarks>
public sealed class AloneWatcher(DiscordClient client, IAudioService audioService, IAudioManager audioManager, ISettingsRepository settingsRepository)
    : BackgroundService
{
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(1);

    private readonly Dictionary<ulong, Alone> _alone = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(LookEvery);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                foreach (var guildId in client.Guilds.Keys)
                {
                    try
                    {
                        await LookAsync(guildId);
                    }
                    catch (Exception e)
                    {
                        // Starts counting again, so a problem that stays is not logged every second.
                        _alone.Remove(guildId);
                        Log.Warning(e, "Could not leave the empty voice channel in {Guild}", guildId);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The bot is stopping.
        }
    }

    private async Task LookAsync(ulong guildId)
    {
        audioService.Players.TryGetPlayer(guildId, out var player);
        // Without a connection nobody knows who is there. After a new one, the channel has to be empty for the whole time again.
        // Without Lavalink there is no player, but the bot can still be in a channel.
        if (!client.AllShardsConnected || !client.Guilds.TryGetValue(guildId, out var guild) || guild.IsUnavailable ||
            (player?.VoiceChannelId ?? guild.VoiceStates.GetValueOrDefault(client.CurrentUser.Id)?.ChannelId) is not { } channelId ||
            !guild.Channels.TryGetValue(channelId, out var channel) || channel.HasPeople())
        {
            _alone.Remove(guildId);
            return;
        }

        if (!_alone.TryGetValue(guildId, out var alone) || alone.Player != player || alone.ChannelId != channel.Id)
        {
            _alone[guildId] = alone = new Alone(player, channel.Id, DateTime.UtcNow);
        }

        var limit = settingsRepository.GetNumber(Constants.LeaveWhenAloneSeconds, 60);
        if (limit <= 0 || DateTime.UtcNow - alone.Since < TimeSpan.FromSeconds(limit))
        {
            return;
        }

        _alone.Remove(guildId);
        Log.Information("Nobody has been in {Channel} for {Seconds} seconds, leaving", channel, limit);
        await audioManager.LeaveAsync(guild);
    }

    private sealed record Alone(ILavalinkPlayer? Player, ulong ChannelId, DateTime Since);
}
