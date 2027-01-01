using System.Collections.Concurrent;
using DSharpPlus.Entities;
using Lavalink4NET.Players;
using Lavalink4NET.Rest.Entities;
using Lavalink4NET.Rest.Entities.Tracks;
using MedicBot.Model;
using MedicBot.Utils;
using Serilog;

namespace MedicBot.Manager;

public partial class AudioManager
{
    // How many requests to join a channel are running, for each server.
    private readonly ConcurrentDictionary<ulong, int> _joining = new();
    private readonly ConcurrentDictionary<ulong, bool> _startingIntros = new();

    public async Task<TimeSpan?> GetLengthAsync(AudioTrack track)
    {
        try
        {
            // Passthrough: the default refuses a Windows path, because of its colon.
            // Bypass: the cache goes by path, and a track that was added again has the same path.
            var loaded = await _audioService.Tracks.LoadTrackAsync(new FileInfo(track.Path).FullName,
                new TrackLoadOptions(TrackSearchMode.None, StrictSearchBehavior.Passthrough, CacheMode.Bypass));
            return loaded is null || loaded.IsLiveStream || loaded.Duration == TimeSpan.MaxValue ? null : loaded.Duration;
        }
        catch (Exception e)
        {
            Log.Warning(e, "Could not find out how long {AudioTrack} is", track);
            return null;
        }
    }

    public async Task<bool> PlayIntroAsync(AudioTrack track, DiscordChannel channel, ulong userId)
    {
        var guild = channel.Guild;
        var file = new FileInfo(track.Path);
        if (!file.Exists)
        {
            Log.Warning("File {FilePath} does not exist, cannot play the intro", file.FullName);
            return false;
        }

        // When two people arrive together, the first one gets the intro.
        if (_joining.GetValueOrDefault(guild.Id) > 0 || !_startingIntros.TryAdd(guild.Id, true))
        {
            return false;
        }

        try
        {
            var player = await GetExistingLavalinkConnection(guild);
            if (player is null)
            {
                var permissions = channel.PermissionsFor(guild.CurrentMember);
                var isElsewhere = guild.VoiceStates.ContainsKey(_client.CurrentUser.Id) && !channel.HasUser(_client.CurrentUser.Id);
                if (isElsewhere || !permissions.HasPermission(DiscordPermission.Connect) ||
                    !permissions.HasPermission(DiscordPermission.Speak))
                {
                    return false;
                }

                // Join, not Move: if the bot got into another channel meanwhile, it stays there.
                player = (await _audioService.Players.RetrieveAsync(guild.Id, channel.Id, SoundPlayer.Factory,
                    Microsoft.Extensions.Options.Options.Create(new LavalinkPlayerOptions()),
                    new PlayerRetrieveOptions { ChannelBehavior = PlayerChannelBehavior.Join })).Player;
                if (player is null)
                {
                    return false;
                }

                await WaitForVoiceConnectionAsync(player);
            }

            // Checked last, because joining takes time. There must be no waiting between this and the sound.
            if (player.VoiceChannelId != channel.Id || player.IsPlaying || !channel.HasUser(userId))
            {
                return false;
            }

            await player.PlayFileAsync(file);
            return true;
        }
        finally
        {
            _startingIntros.TryRemove(guild.Id, out _);
        }
    }

    /// <summary>An intro must not take the bot away from where somebody just called it.</summary>
    private JoinInProgress BeginJoin(ulong guildId)
    {
        _joining.AddOrUpdate(guildId, 1, (_, count) => count + 1);
        return new JoinInProgress(this, guildId);
    }

    private readonly struct JoinInProgress(AudioManager manager, ulong guildId) : IDisposable
    {
        public void Dispose() => manager._joining.AddOrUpdate(guildId, 0, (_, count) => count - 1);
    }
}
