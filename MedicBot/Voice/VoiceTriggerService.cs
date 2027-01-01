using System.Collections.Concurrent;
using DSharpPlus;
using DSharpPlus.Entities;
using MedicBot.Exceptions;
using MedicBot.Manager;
using MedicBot.Options;
using MedicBot.Repository;
using MedicBot.Utils;
using MedicBot.Voice.Matching;
using Microsoft.Extensions.Options;
using Serilog;

namespace MedicBot.Voice;

/// <summary>
///     Plays a track when somebody says "hey medic" and its name. The listener joins the channel MedicBot is in, but only
///     while a person is there who agreed to it, in a server that turned it on.
/// </summary>
public sealed class VoiceTriggerService(
    DiscordClient client, IAudioManager audioManager, IAudioRepository audioRepository, IListeningRepository listeningRepository,
    IOptions<ListeningOptions> options) : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan LookForPeopleEvery = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan NewNamesAfter = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan StopWhenUnusedFor = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan RetryJoinAfter = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LongestAnswer = TimeSpan.FromSeconds(60);

    private readonly ListeningOptions _options = options.Value;
    private readonly VoiceCommandDetector _detector = new(new WakePhrase(options.Value.WakePhrases.Split(',')));
    private readonly Dictionary<ulong, JoinRequest> _joined = [];
    private readonly Dictionary<ulong, DateTime> _failedJoins = [];
    private readonly Dictionary<ulong, DateTime> _unansweredJoins = [];
    private readonly ConcurrentDictionary<ulong, DiscordChannel> _explainTo = [];
    private Matchers? _matchers;
    private DateTime _matchersFrom;
    private Task? _loadingNames;
    private DateTime _lastNeeded;

    public bool IsConfigured => _options.IsConfigured;

    /// <summary>The servers where the listener is in a voice channel now.</summary>
    public bool IsListeningIn(ulong guildId) => _listeningIn.ContainsKey(guildId);

    private readonly ConcurrentDictionary<ulong, ulong> _listeningIn = [];

    /// <summary>
    ///     Writes what was understood into the channel, only for this person, until the bot restarts or this is called again.
    ///     Returns whether it is on now.
    /// </summary>
    public bool ToggleExplanations(DiscordUser user, DiscordChannel channel)
    {
        if (_explainTo.TryRemove(user.Id, out _))
        {
            return false;
        }

        _explainTo[user.Id] = channel;
        return true;
    }

    public void StopExplanations(DiscordUser user) => _explainTo.TryRemove(user.Id, out _);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!IsConfigured)
        {
            Log.Information("Voice commands are not set up");
            return;
        }

        Log.Information("Voice commands are set up");
        await using var listener = new ListenerProcess(_options);
        using var timer = new PeriodicTimer(Tick);
        var nextLook = DateTime.MinValue;
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    while (listener.TryRead(out var e))
                    {
                        Handle(e!);
                    }

                    if (_matchers is { } matchers)
                    {
                        foreach (var command in _detector.Finished(matchers.For, DateTime.UtcNow))
                        {
                            Execute(command);
                        }
                    }

                    if (DateTime.UtcNow >= nextLook)
                    {
                        nextLook = DateTime.UtcNow + LookForPeopleEvery;
                        await FollowAsync(listener);
                    }
                }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested)
                {
                    Log.Error(e, "The voice trigger failed, but goes on");
                    await Task.Delay(1000, stoppingToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The bot is stopping.
        }
    }

    #region Joining

    private async Task FollowAsync(ListenerProcess listener)
    {
        if (_unansweredJoins.Values.Any(asked => DateTime.UtcNow - asked > LongestAnswer))
        {
            Log.Warning("The voice listener does not answer, stopping it");
            await listener.StopAsync();
        }

        if (!listener.IsRunning)
        {
            _joined.Clear();
            _listeningIn.Clear();
            _failedJoins.Clear();
            _unansweredJoins.Clear();
            _detector.Forget();
        }

        var wanted = client.Guilds.Values.Select(FindPeople).OfType<JoinRequest>().ToDictionary(r => r.GuildId);
        // Everywhere it is, was asked to be, or could not join properly. One request too many does no harm.
        foreach (var guildId in _joined.Keys.Union(_listeningIn.Keys).Union(_failedJoins.Keys).Except(wanted.Keys).ToArray())
        {
            _joined.Remove(guildId);
            _listeningIn.TryRemove(guildId, out _);
            _failedJoins.Remove(guildId);
            _unansweredJoins.Remove(guildId);
            _detector.Forget(guildId);
            await listener.SendAsync(new LeaveRequest(guildId));
        }

        if (wanted.Count == 0)
        {
            if (listener.IsRunning && DateTime.UtcNow - _lastNeeded > StopWhenUnusedFor)
            {
                Log.Information("Nobody uses voice commands now, stopping the voice listener");
                await listener.StopAsync();
            }

            return;
        }

        _lastNeeded = DateTime.UtcNow;
        RefreshNames();
        foreach (var request in wanted.Values)
        {
            if (_failedJoins.TryGetValue(request.GuildId, out var failed) && DateTime.UtcNow - failed < RetryJoinAfter)
            {
                continue;
            }

            if (_joined.TryGetValue(request.GuildId, out var joined) && joined.ChannelId == request.ChannelId &&
                joined.Speakers.SequenceEqual(request.Speakers))
            {
                continue;
            }

            if (await listener.EnsureStartedAsync() && await listener.SendAsync(request))
            {
                _joined[request.GuildId] = request;
                _unansweredJoins[request.GuildId] = DateTime.UtcNow;
            }
        }
    }

    private JoinRequest? FindPeople(DiscordGuild guild)
    {
        if (!listeningRepository.IsServerOn(guild.Id))
        {
            return null;
        }

        var channel = FindOwnChannel(guild);
        if (channel is null)
        {
            return null;
        }

        var speakers = channel.GetNonBotUsers().Select(member => member.Id).Where(listeningRepository.HasAgreed).Order().ToArray();
        return speakers.Length == 0 ? null : new JoinRequest(guild.Id, channel.Id, speakers);
    }

    private DiscordChannel? FindOwnChannel(DiscordGuild guild) => guild.Channels.Values
        .FirstOrDefault(c => c.Type == DiscordChannelType.Voice && c.Users.Any(u => u.Id == client.CurrentUser.Id));

    #endregion

    #region Listening

    private void Handle(ListenerEvent listenerEvent)
    {
        switch (listenerEvent)
        {
            case ListenerJoined joined:
                _failedJoins.Remove(joined.GuildId);
                _unansweredJoins.Remove(joined.GuildId);
                if (_listeningIn.GetValueOrDefault(joined.GuildId) != joined.ChannelId)
                {
                    _listeningIn[joined.GuildId] = joined.ChannelId;
                    Log.Information("The voice listener joined channel {Channel}", joined.ChannelId);
                }

                break;
            case ListenerLeft left:
                _listeningIn.TryRemove(left.GuildId, out _);
                _detector.Forget(left.GuildId);
                Log.Information("The voice listener left server {Guild}: {Reason}", left.GuildId, left.Reason);
                // Try again, but not at once: somebody may have thrown it out. An answer to a request can come after the
                // next request to join, so it must not cancel that.
                if (!left.WasAsked && _joined.Remove(left.GuildId))
                {
                    _unansweredJoins.Remove(left.GuildId);
                    _failedJoins[left.GuildId] = DateTime.UtcNow;
                }

                break;
            case SpeechStarted started when !MayListen(started.GuildId, started.UserId):
                _detector.Forget(started.GuildId, started.UserId);
                break;
            case SpeechHeard heard when !MayListen(heard.GuildId, heard.UserId):
                _detector.Forget(heard.GuildId, heard.UserId);
                break;
            case SpeechStarted started:
                _detector.SpeechStarted(started.GuildId, started.UserId, DateTime.UtcNow);
                break;
            case SpeechHeard heard when _matchers is { } matchers:
                if (_detector.SpeechHeard(heard.GuildId, heard.UserId, heard.Text, matchers.For(heard.GuildId), DateTime.UtcNow) is { } command)
                {
                    Execute(command);
                }

                break;
        }
    }

    private bool MayListen(ulong guildId, ulong userId) => listeningRepository.IsServerOn(guildId) && listeningRepository.HasAgreed(userId);

    private void RefreshNames()
    {
        if (_loadingNames is { IsCompleted: false } || DateTime.UtcNow - _matchersFrom < NewNamesAfter)
        {
            return;
        }

        _matchersFrom = DateTime.UtcNow;
        _loadingNames = Task.Run(() =>
        {
            try
            {
                var tracks = audioRepository.All().Select(t => (t.IsGlobal, Spoken: new SpokenTrack(t.Id.ToString(), [t.Name, ..t.Aliases ?? []]))).ToArray();
                _matchers = new Matchers(new TrackMatcher(tracks.Select(t => t.Spoken)), new TrackMatcher(tracks.Where(t => t.IsGlobal).Select(t => t.Spoken)));
            }
            catch (Exception e)
            {
                Log.Warning(e, "Could not load the track names for voice commands, using the old ones");
            }
        });
    }

    #endregion

    // Does not wait: the next command must not wait for this one.
    private void Execute(VoiceCommand command) => _ = Task.Run(async () =>
    {
        if (!MayListen(command.GuildId, command.UserId))
        {
            return;
        }

        string result;
        try
        {
            result = await PlayAsync(command);
        }
        catch (UnauthorizedException e)
        {
            result = e.InnerException?.Message ?? "You can't play this.";
        }
        catch (Exception e)
        {
            Log.Error(e, "A voice command failed");
            result = "Something went wrong.";
        }

        if (_explainTo.TryGetValue(command.UserId, out var channel) && channel.GuildId == command.GuildId && MayListen(command.GuildId, command.UserId))
        {
            try
            {
                var closest = string.Join(", ", command.Match.Candidates.Take(3).Select(c => $"`{c.Name}` {1 - c.Distance:0%}"));
                await channel.SendMessageAsync($"I heard: `{command.Words.Replace('`', ' ')}`\nClosest: {(closest.Length == 0 ? "nothing" : closest)}\n{result}");
            }
            catch (Exception e)
            {
                Log.Warning(e, "Could not explain a voice command");
            }
        }
    });

    private async Task<string> PlayAsync(VoiceCommand command)
    {
        // No words in the log: they are what a person said.
        if (command.Match.Track is not { } spoken)
        {
            Log.Information("Voice command from {User}: no track fits", command.UserId);
            return "No track fits well enough.";
        }

        // Things can have changed since the person spoke. Never join again because of an old command.
        if (!client.Guilds.TryGetValue(command.GuildId, out var guild) || FindOwnChannel(guild) is not { } channel ||
            channel.Users.All(u => u.Id != command.UserId))
        {
            return "You are not in my voice channel any more.";
        }

        // Read again: playing writes the whole track back, and an old copy would undo changes.
        var track = audioRepository.FindById(spoken.Id);
        if (track is null || (!track.IsGlobal && !Constants.WhitelistedGuilds.Contains(guild.Id)))
        {
            return "This track can't be played here.";
        }

        Log.Information("Voice command from {User}: playing {Track}", command.UserId, track.Name);
        await audioManager.PlayAsync(track, guild, await guild.GetMemberAsync(command.UserId));
        return $"Playing `{track.Name}`.";
    }

    /// <summary>A track that a server may not play must not win there, or show its name.</summary>
    private sealed record Matchers(TrackMatcher All, TrackMatcher Global)
    {
        public TrackMatcher For(ulong guildId) => Constants.WhitelistedGuilds.Contains(guildId) ? All : Global;
    }
}
