using System.Collections.Concurrent;
using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;
using MedicBot.Repository;
using MedicBot.Utils;
using Serilog;

namespace MedicBot.EventHandler;

public class VoiceStateHandler : IVoiceStateHandler
{
    private readonly ConcurrentDictionary<ulong, ConcurrentDictionary<ulong, UserVoiceStateInfo>> _voiceStateTrackers = new();
    private readonly DiscordClient _client;
    private readonly ISettingsRepository _settingsRepository;
    private readonly IUserPointsRepository _userPointsRepository;
    private bool _isTracking;
    private int _minNumberOfUsersNeededToEarnPoints;

    public VoiceStateHandler(DiscordClient client, ISettingsRepository settingsRepository, IUserPointsRepository userPointsRepository)
    {
        _client = client;
        _settingsRepository = settingsRepository;
        _userPointsRepository = userPointsRepository;
        UpdateThreshold();
        _isTracking = true;
    }

    private void UpdateThreshold()
    {
        _minNumberOfUsersNeededToEarnPoints =
            _settingsRepository.GetValue<int>(Constants.MinNumberOfUsersNeededToEarnPoints);
    }

    public async Task DiscordOnVoiceStateUpdated(DiscordClient sender, VoiceStateUpdatedEventArgs e)
    {
        // v5 voice states carry channel IDs; the channel objects come from the cache through GetChannelAsync.
        var user = await e.GetUserAsync();
        if (user is null || user.IsBot)
        {
            return;
        }

        UpdateThreshold();
        var beforeChannel = e.Before is null ? null : await e.Before.GetChannelAsync();
        var afterChannel = await e.After.GetChannelAsync();

        if (beforeChannel is null && afterChannel is not null)
        {
            TrackerUserJoin(user, afterChannel.CountNonBotUsers(), afterChannel);
        }
        else if (beforeChannel is not null && afterChannel is null)
        {
            TrackerUserDisconnect(user, beforeChannel.CountNonBotUsers(), beforeChannel);
        }
        else if (beforeChannel is not null && afterChannel is not null && beforeChannel.Id != afterChannel.Id)
        {
            TrackerUserChangeChannel(user, beforeChannel, afterChannel);
        }
    }

    private void TrackerUserJoin(DiscordUser eventUser, int nonBotUsersCount, DiscordChannel channel)
    {
        Log.Debug("Join event of {User} to {Channel}", eventUser, channel);
        if (nonBotUsersCount < _minNumberOfUsersNeededToEarnPoints)
        {
            Log.Debug(
                "{Channel} does not have enough users to earn points (Current minimum is: {Minimum}, channel has {Current} users",
                channel, _minNumberOfUsersNeededToEarnPoints, nonBotUsersCount);
        }
        else
        {
            TrackAllInChannel(channel);
        }
    }

    private void TrackAllInChannel(DiscordChannel channel)
    {
        if (!_isTracking)
        {
            return;
        }

        foreach (var member in channel.GetNonBotUsers())
        {
            var usersDict = _voiceStateTrackers.GetOrAdd(channel.Id, _ => new ConcurrentDictionary<ulong, UserVoiceStateInfo>());

            if (usersDict.ContainsKey(member.Id))
            {
                continue;
            }

            usersDict.TryAdd(member.Id, new UserVoiceStateInfo(member) {StartTime = DateTime.UtcNow});
            Log.Information("Now tracking user {User}", member);
        }
    }

    private void TrackerUserDisconnect(DiscordUser eventUser, int nonBotUsersCount, DiscordChannel channel)
    {
        Log.Debug("Disconnect event of {User} from {Channel}", eventUser, channel);
        if (nonBotUsersCount < _minNumberOfUsersNeededToEarnPoints)
        {
            TrackerRemoveChannel(channel.Id);
        }
        else
        {
            TrackerRemoveUser(eventUser, channel.Id);
        }
    }

    public async Task TrackerUserAddPointsAsync(ulong userId)
    {
        var user = await _client.GetUserAsync(userId);
        TrackerUserAddPoints(user);
    }

    public void TrackerUserAddPoints(DiscordUser user)
    {
        UserVoiceStateInfo? voiceStateInfo = null;
        ConcurrentDictionary<ulong, UserVoiceStateInfo>? usersDict = null;
        foreach (var channelIdUsersDictPair in _voiceStateTrackers)
        {
            var currentUsersDict = channelIdUsersDictPair.Value;
            foreach (var userIdStateInfoPair in currentUsersDict)
            {
                var currentUserId = userIdStateInfoPair.Key;
                var currentUserState = userIdStateInfoPair.Value;
                if (currentUserId == user.Id)
                {
                    voiceStateInfo = currentUserState;
                    usersDict = currentUsersDict;
                    break;
                }
            }
        }
        if (voiceStateInfo == null || usersDict == null)
        {
            Log.Debug("{User} is not being tracked, nothing to add", user);
            return;
        }

        Log.Debug("Found tracked user info {UserVoiceStateInfo}", voiceStateInfo);
        var secondsToAdd = (int)Math.Floor((DateTime.UtcNow - voiceStateInfo.StartTime).TotalSeconds);
        // Keeps the part of a second that is not paid yet. Only the caller that replaces the entry pays, so asking for the
        // balance twice at the same time does not pay twice.
        var next = new UserVoiceStateInfo(user) { StartTime = voiceStateInfo.StartTime.AddSeconds(secondsToAdd) };
        if (secondsToAdd <= 0 || !usersDict.TryUpdate(user.Id, next, voiceStateInfo))
        {
            return;
        }

        try
        {
            _userPointsRepository.AddPoints(user.Id, secondsToAdd);
        }
        catch
        {
            // Not saved, so it is paid next time.
            usersDict.TryUpdate(user.Id, voiceStateInfo, next);
            throw;
        }

        Log.Information("Added {Points} points to {User}", secondsToAdd, voiceStateInfo.User);
    }

    private void TrackerRemoveUser(DiscordUser eventUser, ulong channelId)
    {
        Log.Debug("Removing user {User} from the tracker list", eventUser);
        if (!_voiceStateTrackers.TryGetValue(channelId, out var usersDict) ||
            !usersDict.TryRemove(eventUser.Id, out var voiceStateInfo))
        {
            return;
        }

        voiceStateInfo.FinishTime = DateTime.UtcNow;
        var pointsToAdd = voiceStateInfo.GetTimeSpentInVoice();
        _userPointsRepository.AddPoints(eventUser.Id, (int)Math.Floor(pointsToAdd.TotalSeconds));
        Log.Information("Added {Points} points to {User}", pointsToAdd, voiceStateInfo.User);
    }

    private void TrackerRemoveChannel(ulong channelId)
    {
        Log.Debug("Removing everyone in channel with ID: {ChannelId} from the tracker list", channelId);
        if (!_voiceStateTrackers.TryGetValue(channelId, out var usersDict))
        {
            Log.Debug("Channel with ID: {ChannelId} was not being tracked", channelId);
            return;
        }

        foreach (var userId in usersDict.Keys)
        {
            if (!usersDict.TryRemove(userId, out var voiceStateInfo))
            {
                continue;
            }

            voiceStateInfo.FinishTime = DateTime.UtcNow;
            var points = (int)Math.Floor(voiceStateInfo.GetTimeSpentInVoice().TotalSeconds);
            try
            {
                _userPointsRepository.AddPoints(voiceStateInfo.User.Id, points);
            }
            catch (Exception e) when (e is not TimeoutException)
            {
                // The others still get theirs. A timeout means that the database is gone, so trying them takes forever.
                Log.Error(e, "Could not save {Points} points of {User}", points, voiceStateInfo.User);
            }
        }
    }

    private void TrackerUserChangeChannel(DiscordUser user, DiscordChannel beforeChannel, DiscordChannel afterChannel)
    {
        TrackerUserDisconnect(user, beforeChannel.CountNonBotUsers(), beforeChannel);
        TrackerUserJoin(user, afterChannel.CountNonBotUsers(), afterChannel);
    }

    public void StartTracking()
    {
        UpdateThreshold();
        Log.Information("Initialize tracking");
        RemoveThoseWhoLeft();
        var allPopulatedVoiceChannels = _client.Guilds.Values.SelectMany(guild =>
            guild.Channels.Values.Where(channel =>
                channel.Type == DiscordChannelType.Voice &&
                channel.Users.Count(member => !member.IsBot) >= _minNumberOfUsersNeededToEarnPoints));
        var channelCounter = 0;
        foreach (var channel in allPopulatedVoiceChannels)
        {
            TrackAllInChannel(channel);
            channelCounter++;
        }

        Log.Information("Started tracking {Count} populated channel(s)", channelCounter);
    }

    /// <summary>
    ///     Discord does not say who left while the bot was not connected. Without this, they would go on earning points.
    /// </summary>
    private void RemoveThoseWhoLeft()
    {
        foreach (var (channelId, usersDict) in _voiceStateTrackers)
        {
            var channel = _client.Guilds.Values.Select(guild => guild.Channels.GetValueOrDefault(channelId)).FirstOrDefault(c => c is not null);
            if (channel is null)
            {
                continue; // Its server is not available yet. This runs again when it is.
            }

            var present = channel.GetNonBotUsers().Select(member => member.Id).ToHashSet();
            foreach (var (userId, info) in usersDict)
            {
                if (!present.Contains(userId))
                {
                    TrackerRemoveUser(info.User, channelId);
                }
            }

            if (present.Count < _minNumberOfUsersNeededToEarnPoints)
            {
                TrackerRemoveChannel(channelId);
            }
        }
    }

    /// <summary>
    ///     Pays everyone who is in voice. Without this, they lost their points whenever the bot stopped.
    /// </summary>
    public void StopTracking()
    {
        _isTracking = false;
        foreach (var channelId in _voiceStateTrackers.Keys)
        {
            TrackerRemoveChannel(channelId);
        }
    }

    public void ReloadTracking()
    {
        UpdateThreshold();
        if (!_isTracking)
        {
            return;
        }

        foreach (var (channelId, _) in _voiceStateTrackers)
        {
            TrackerRemoveChannel(channelId);
        }

        StartTracking();
    }
}

internal class UserVoiceStateInfo
{
    public UserVoiceStateInfo(DiscordUser user)
    {
        User = user;
    }

    public DiscordUser User { get; }
    public DateTime StartTime { get; init; }
    public DateTime FinishTime { get; set; }

    public TimeSpan GetTimeSpentInVoice()
    {
        return FinishTime - StartTime;
    }
}