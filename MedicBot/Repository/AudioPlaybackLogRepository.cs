using MedicBot.Model;
using MedicBot.Utils;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Serilog;

namespace MedicBot.Repository;

public class AudioPlaybackLogRepository : IAudioPlaybackLogRepository
{
    private readonly IMongoCollection<AudioPlaybackLog> _collection;

    public AudioPlaybackLogRepository(IMongoDatabase database)
    {
        _collection = database.GetCollection<AudioPlaybackLog>(AudioPlaybackLog.CollectionName);
        _collection.CreateIndexInBackground(Builders<AudioPlaybackLog>.IndexKeys
            .Ascending(l => l.AudioTrack.Id).Descending(l => l.Timestamp));
        _collection.CreateIndexInBackground(Builders<AudioPlaybackLog>.IndexKeys
            .Ascending(l => l.UserId).Ascending(l => l.AudioTrack.Id).Descending(l => l.Timestamp));
        Log.Information(string.Format(Constants.DbCollectionInitializedFormatString, AudioPlaybackLog.CollectionName));
    }

    public IEnumerable<AudioPlaybackLog> GetGlobalLog()
    {
        return _collection.Find(_ => true).ToEnumerable();
    }

    public IEnumerable<AudioPlaybackLog> GetUserLog(ulong userId)
    {
        return _collection.Find(t => t.UserId == userId).ToEnumerable();
    }

    public List<RecentAudioTrack> GetLastPlayed(bool onlyGlobal, int limit)
    {
        // Sorted like the index, so that MongoDB only reads the first entry of each track and not the whole log.
        var plays = _collection.Aggregate()
            .Sort(Builders<AudioPlaybackLog>.Sort.Ascending(l => l.AudioTrack.Id).Descending(l => l.Timestamp))
            .Group(l => l.AudioTrack.Id, g => new { TrackId = g.Key, Last = g.First().Timestamp })
            .Sort(new BsonDocument("Last", -1));
        return WithTracks(plays, onlyGlobal, limit, g => g["Last"].ToUniversalTime().Ticks);
    }

    public List<RecentAudioTrack> GetMostPlayed(ulong userId, bool onlyGlobal, int limit)
    {
        var plays = _collection.Aggregate()
            .Match(l => l.UserId == userId)
            .Group(l => l.AudioTrack.Id, g => new { TrackId = g.Key, Count = g.LongCount(), Last = g.Max(l => l.Timestamp) })
            // The last play decides between tracks that were played equally often.
            .Sort(new BsonDocument { { "Count", -1 }, { "Last", -1 } });
        return WithTracks(plays, onlyGlobal, limit, g => g["Count"].ToInt64());
    }

    /// <summary>Replaces the track IDs with the tracks. The log has copies of them, but as they were when they were played.</summary>
    private static List<RecentAudioTrack> WithTracks<T>(IAggregateFluent<T> plays, bool onlyGlobal, int limit, Func<BsonDocument, long> count)
    {
        return plays
            .Lookup(AudioTrack.CollectionName, "TrackId", "_id", "Tracks")
            .Unwind("Tracks")
            .Match(onlyGlobal ? new BsonDocument("Tracks.IsGlobal", true) : [])
            .Limit(limit)
            .ToList()
            .ConvertAll(g => new RecentAudioTrack
            {
                AudioTrack = BsonSerializer.Deserialize<AudioTrack>(g["Tracks"].AsBsonDocument), Count = count(g)
            });
    }

    public async Task AddAsync(AudioPlaybackLog audioPlaybackLog)
    {
        await _collection.InsertOneAsync(audioPlaybackLog);
    }

    public async Task DeleteAsync(ObjectId id)
    {
        await _collection.DeleteOneAsync(t => t.Id == id);
    }
}
