using System.Collections.Concurrent;
using MedicBot.Model;
using MongoDB.Driver;

namespace MedicBot.Repository;

/// <summary>Kept in memory too, because every message in every server needs it.</summary>
public class ChatSettingsRepository : IChatSettingsRepository
{
    private readonly IMongoCollection<ChatSettings> _collection;
    private readonly SemaphoreSlim _writing = new(1);
    private readonly Lock _loadLock = new();
    private Task<ConcurrentDictionary<ulong, ChatSettings>>? _loading;

    public ChatSettingsRepository(IMongoDatabase database)
    {
        _collection = database.GetCollection<ChatSettings>(ChatSettings.CollectionName);
    }

    public async Task<ChatSettings> GetAsync(ulong guildId)
    {
        return (await LoadAsync()).GetValueOrDefault(guildId) ?? new ChatSettings { Id = guildId };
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

    // All messages share one request, also while the database does not answer. Only a failed one is made again.
    private Task<ConcurrentDictionary<ulong, ChatSettings>> LoadAsync()
    {
        lock (_loadLock)
        {
            return _loading is null or { IsFaulted: true } or { IsCanceled: true } ? _loading = ReadAllAsync() : _loading;
        }
    }

    private async Task<ConcurrentDictionary<ulong, ChatSettings>> ReadAllAsync()
    {
        var all = await _collection.Find(FilterDefinition<ChatSettings>.Empty).ToListAsync();
        return new ConcurrentDictionary<ulong, ChatSettings>(all.Select(s => KeyValuePair.Create(s.Id, s)));
    }
}
