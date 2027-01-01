using MedicBot.Model;
using MongoDB.Bson;

namespace MedicBot.Repository;

public interface IAudioPlaybackLogRepository
{
    IEnumerable<AudioPlaybackLog> GetGlobalLog();
    IEnumerable<AudioPlaybackLog> GetUserLog(ulong userId);
    /// <summary>The last play of each track, newest first.</summary>
    List<AudioPlaybackLog> GetLastPlays(bool onlyGlobal, int limit);

    /// <summary>The tracks this person plays most, as they are now. Deleted ones are left out.</summary>
    List<RecentAudioTrack> GetMostPlayed(ulong userId, bool onlyGlobal, int limit);
    Task AddAsync(AudioPlaybackLog audioPlaybackLog);
    Task DeleteAsync(ObjectId id);
}
