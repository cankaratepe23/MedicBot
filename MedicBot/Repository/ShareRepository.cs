using System.Security.Cryptography;
using MedicBot.Model;
using MedicBot.Utils;
using MongoDB.Bson;
using MongoDB.Driver;
using Serilog;

namespace MedicBot.Repository;

public class ShareRepository : IShareRepository
{
    private const int CodeLength = 8;

    // Without 0, O, o, 1, l and I, which look alike.
    private const string CodeCharacters = "23456789abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ";

    private readonly IMongoCollection<Share> _collection;

    public ShareRepository(IMongoDatabase database)
    {
        _collection = database.GetCollection<Share>(Share.CollectionName);
        // One link per person and track, also when two requests come at the same time.
        _collection.CreateIndexInBackground(
            Builders<Share>.IndexKeys.Ascending(s => s.UserId).Ascending(s => s.TrackId), new CreateIndexOptions { Unique = true });
        _collection.CreateIndexInBackground(Builders<Share>.IndexKeys.Ascending(s => s.TrackId));
        Log.Information(string.Format(Constants.DbCollectionInitializedFormatString, Share.CollectionName));
    }

    public async Task<Share?> FindAsync(string code)
    {
        return await _collection.Find(s => s.Code == code).FirstOrDefaultAsync();
    }

    public async Task<Share> GetOrCreateAsync(ObjectId trackId, ulong userId)
    {
        for (var attempt = 1;; attempt++)
        {
            var existing = await _collection.Find(s => s.UserId == userId && s.TrackId == trackId).FirstOrDefaultAsync();
            if (existing is not null)
            {
                return existing;
            }

            var share = new Share
            {
                Code = RandomNumberGenerator.GetString(CodeCharacters, CodeLength), TrackId = trackId, UserId = userId, CreatedAt = DateTime.UtcNow
            };
            try
            {
                await _collection.InsertOneAsync(share);
                return share;
            }
            catch (MongoWriteException e) when (e.WriteError?.Category == ServerErrorCategory.DuplicateKey && attempt < 5)
            {
                // Either the code is taken, or another request of the same person was faster.
            }
        }
    }

    public async Task<List<Share>> GetByUserAsync(ulong userId)
    {
        return await _collection.Find(s => s.UserId == userId).SortByDescending(s => s.CreatedAt).ToListAsync();
    }

    public async Task DeleteAsync(string code)
    {
        await _collection.DeleteOneAsync(s => s.Code == code);
    }

    public async Task DeleteByTrackAsync(ObjectId trackId)
    {
        await _collection.DeleteManyAsync(s => s.TrackId == trackId);
    }
}
