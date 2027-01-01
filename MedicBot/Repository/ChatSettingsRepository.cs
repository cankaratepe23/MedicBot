using System.Collections.Concurrent;
using MedicBot.Model;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Serilog;

namespace MedicBot.Repository;

/// <summary>Kept in memory too, because every message in every server needs it.</summary>
public class ChatSettingsRepository : IChatSettingsRepository
{
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(1), MessagePatience = TimeSpan.FromSeconds(2);

    private readonly IMongoCollection<ChatSettings> _collection;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _writing = new(1);
    private readonly Lock _loadLock = new();
    private Task<ConcurrentDictionary<ulong, ChatSettings?>>? _loading;
    private DateTimeOffset _failedAt;

    public ChatSettingsRepository(IMongoDatabase database, TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
        _collection = database.GetCollection<ChatSettings>(ChatSettings.CollectionName);
    }

    public async Task<ChatSettings> GetAsync(ulong guildId)
    {
        return (await LoadAsync()).TryGetValue(guildId, out var settings)
            ? settings ?? throw new MongoException("The chat settings of this server are broken in the database.")
            : new ChatSettings { Id = guildId };
    }

    public async Task<ChatSettings?> GetIfKnownAsync(ulong guildId)
    {
        try
        {
            return await GetAsync(guildId).WaitAsync(MessagePatience);
        }
        catch (Exception)
        {
            // The load itself writes this to the log, once and not for every message.
            return null;
        }
    }

    public async Task ChangeAsync(ulong guildId, Func<ChatSettings, ChatSettings> change)
    {
        await _writing.WaitAsync();
        try
        {
            var changed = change(await GetAsync(guildId));
            await _collection.ReplaceOneAsync(s => s.Id == guildId, changed, new ReplaceOptions { IsUpsert = true });
            (await LoadAsync())[guildId] = changed;
        }
        finally
        {
            _writing.Release();
        }
    }

    // All messages share one request, also while the database does not answer. Only a failed one is made again, after a while.
    private Task<ConcurrentDictionary<ulong, ChatSettings?>> LoadAsync()
    {
        lock (_loadLock)
        {
            return _loading is null || (_loading is { IsCompleted: true, IsCompletedSuccessfully: false } && IsTimeToRetry()) ? _loading = ReadAllAsync() : _loading;
        }
    }

    // A failure in the future means that the clock was set back.
    private bool IsTimeToRetry() => _timeProvider.GetUtcNow() - _failedAt is var passed && (passed < TimeSpan.Zero || passed >= RetryAfter);

    private async Task<ConcurrentDictionary<ulong, ChatSettings?>> ReadAllAsync()
    {
        try
        {
            var all = new ConcurrentDictionary<ulong, ChatSettings?>();
            var documents = await _collection.Find(FilterDefinition<ChatSettings>.Empty).As<BsonDocument>().ToListAsync();
            foreach (var document in documents.Where(d => d["_id"].IsInt64))
            {
                all[(ulong)document["_id"].AsInt64] = Read(document);
            }

            return all;
        }
        catch (Exception e)
        {
            Log.Warning(e, "The chat settings could not be loaded");
            _failedAt = _timeProvider.GetUtcNow();
            throw;
        }
    }

    /// <summary>Returns null for a broken document, so that the other servers keep their settings and nothing overwrites it.</summary>
    private static ChatSettings? Read(BsonDocument document)
    {
        try
        {
            return BsonSerializer.Deserialize<ChatSettings>(document);
        }
        catch (Exception e) when (e is FormatException or BsonException)
        {
            Log.Error(e, "The chat settings of server {GuildId} are broken", document["_id"]);
            return null;
        }
    }
}
