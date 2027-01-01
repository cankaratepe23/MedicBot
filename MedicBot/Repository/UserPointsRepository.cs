using MedicBot.Model;
using MedicBot.Utils;
using MongoDB.Driver;
using Serilog;

namespace MedicBot.Repository;

public class UserPointsRepository : IUserPointsRepository
{
    private readonly IMongoCollection<UserPoints> _collection;
    private readonly ISettingsRepository _settingsRepository;

    public UserPointsRepository(IMongoDatabase database, ISettingsRepository settingsRepository)
    {
        _collection = database.GetCollection<UserPoints>(UserPoints.CollectionName);
        _settingsRepository = settingsRepository;
        Log.Information(Constants.DbCollectionInitializedUserPoints);
    }

    public UserPoints? Get(ulong userId)
    {
        return _collection.Find(p => p.Id == userId).FirstOrDefault();
    }

    public int GetPoints(ulong userId)
    {
        var userPoints = Get(userId) ??
                         UpdateOrCreate(userId, Builders<UserPoints>.Update.SetOnInsert(p => p.Score,
                             _settingsRepository.GetValue<int>(Constants.DefaultScore) * 100));
        return userPoints.Score;
    }

    public UserPoints AddPoints(ulong userId, int score)
    {
        return UpdateOrCreate(userId, Builders<UserPoints>.Update.Inc(p => p.Score, score));
    }

    // One step in the database. Reading, changing and writing back lost points when two changes came at the same time.
    private UserPoints UpdateOrCreate(ulong userId, UpdateDefinition<UserPoints> update)
    {
        return _collection.FindOneAndUpdate<UserPoints>(p => p.Id == userId, update,
            new FindOneAndUpdateOptions<UserPoints> {IsUpsert = true, ReturnDocument = ReturnDocument.After});
    }
}
