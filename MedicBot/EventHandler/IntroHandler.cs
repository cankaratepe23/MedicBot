using System.Collections.Concurrent;
using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;
using MedicBot.Manager;
using MedicBot.Repository;
using MedicBot.Utils;
using Serilog;

namespace MedicBot.EventHandler;

/// <summary>Plays the intro of a person who joins voice. There is one instance, because it remembers who had theirs.</summary>
public sealed class IntroHandler(IIntroRepository introRepository, IAudioRepository audioRepository, IAudioManager audioManager,
    IUserManager userManager, ISettingsRepository settingsRepository) : IEventHandler<VoiceStateUpdatedEventArgs>
{
    private readonly ConcurrentDictionary<ulong, DiscordVoiceState> _lastJoins = new();
    private readonly ConcurrentDictionary<ulong, DateTime> _lastIntros = new();

    public Task HandleEventAsync(DiscordClient sender, VoiceStateUpdatedEventArgs eventArgs)
    {
        // Moving, muting and turning on a camera come here too, but then there was a channel before.
        if (eventArgs.Before?.ChannelId is null && eventArgs.After.ChannelId is not null)
        {
            // Does not wait: the gateway needs this task to receive the next event.
            _ = Task.Run(() => PlayIntroAsync(sender, eventArgs.After));
        }

        return Task.CompletedTask;
    }

    private async Task PlayIntroAsync(DiscordClient client, DiscordVoiceState join)
    {
        var userId = join.UserId;
        try
        {
            if (!client.Guilds.TryGetValue(join.GuildId ?? 0, out var guild) ||
                !guild.Channels.TryGetValue(join.ChannelId ?? 0, out var channel) || channel.Type != DiscordChannelType.Voice ||
                !await introRepository.IsServerOnAsync(guild.Id) || await introRepository.GetTrackIdAsync(userId) is not { } trackId)
            {
                return;
            }

            // The person hears nothing until their own connection is up.
            _lastJoins[userId] = join;
            await Task.Delay(Math.Max(0, settingsRepository.GetNumber(Constants.IntroDelayMs, 1000)));
            if (_lastJoins[userId] != join || !channel.HasUser(userId) || HadIntroRecently(userId))
            {
                return;
            }

            var track = audioRepository.FindById(trackId);
            if (track is null || !track.IsAllowedIn(guild) || userManager.IsMuted(await guild.GetMemberAsync(userId)))
            {
                return;
            }

            // Set before playing, so leaving and coming back meanwhile does not play it twice.
            _lastIntros[userId] = DateTime.UtcNow;
            var hasPlayed = false;
            try
            {
                hasPlayed = await audioManager.PlayIntroAsync(track, channel, userId);
            }
            finally
            {
                if (!hasPlayed)
                {
                    _lastIntros.TryRemove(userId, out _);
                }
            }

            if (hasPlayed)
            {
                Log.Information("Played the intro {AudioTrack} of {User}", track, userId);
            }
        }
        catch (Exception e)
        {
            Log.Warning(e, "Could not play the intro of {User}", userId);
        }
    }

    private bool HadIntroRecently(ulong userId)
    {
        return _lastIntros.TryGetValue(userId, out var last) &&
               DateTime.UtcNow - last < TimeSpan.FromMinutes(settingsRepository.GetNumber(Constants.IntroCooldownMinutes, 10));
    }
}
