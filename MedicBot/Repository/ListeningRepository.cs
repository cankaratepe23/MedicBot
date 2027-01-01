using System.Collections.Concurrent;
using MedicBot.Model;
using MongoDB.Driver;

namespace MedicBot.Repository;

/// <summary>Kept in memory too, because it is read every second while the bot is in voice.</summary>
public class ListeningRepository : IListeningRepository
{
    private readonly IMongoCollection<ListeningConsent> _collection;
    private readonly ConcurrentDictionary<ulong, int> _changes = [];
    private readonly SemaphoreSlim _writing = new(1);
    private readonly Lazy<ConcurrentDictionary<ulong, ListeningConsent>> _consents;

    public ListeningRepository(IMongoDatabase database)
    {
        _collection = database.GetCollection<ListeningConsent>(ListeningConsent.CollectionName);
        // PublicationOnly: try again the next time if the database does not answer.
        _consents = new Lazy<ConcurrentDictionary<ulong, ListeningConsent>>(() => new ConcurrentDictionary<ulong, ListeningConsent>(
            _collection.Find(FilterDefinition<ListeningConsent>.Empty).ToEnumerable().Select(c => KeyValuePair.Create(c.Id, c))), LazyThreadSafetyMode.PublicationOnly);
    }

    public bool IsServerOn(ulong guildId) => _consents.Value.TryGetValue(guildId, out var consent) && consent.IsServer;

    public bool HasAgreed(ulong userId) => _consents.Value.TryGetValue(userId, out var consent) && !consent.IsServer;

    public Task SetServerAsync(ulong guildId, bool isOn) => SetAsync(guildId, true, isOn);

    public Task SetAgreedAsync(ulong userId, bool hasAgreed) => SetAsync(userId, false, hasAgreed);

    private async Task SetAsync(ulong id, bool isServer, bool isOn)
    {
        // Commands can overlap, and a slow "on" must not undo a later "off".
        var change = _changes.AddOrUpdate(id, 1, (_, last) => last + 1);
        if (!isOn)
        {
            // First in memory: stop listening even if the database does not answer.
            _consents.Value.TryRemove(id, out _);
        }

        await _writing.WaitAsync();
        try
        {
            if (_changes[id] != change)
            {
                // A later command decides, and it is waiting for its turn.
                return;
            }

            if (!isOn)
            {
                await _collection.DeleteOneAsync(c => c.Id == id);
                return;
            }

            var consent = new ListeningConsent { Id = id, IsServer = isServer, Since = DateTime.UtcNow };
            await _collection.ReplaceOneAsync(c => c.Id == id, consent, new ReplaceOptions { IsUpsert = true });
            if (_changes[id] == change)
            {
                _consents.Value[id] = consent;
            }
        }
        finally
        {
            _writing.Release();
        }
    }
}
