using Fastenshtein;
using MedicBot.Model;
using MedicBot.Utils;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Linq;
using MongoDB.Driver.Search;
using Serilog;

namespace MedicBot.Repository;

public class AudioRepository : IAudioRepository
{
    private static readonly Collation[] IgnoringCase =
        [new("tr", strength: CollationStrength.Secondary), new("en", strength: CollationStrength.Secondary)];

    private readonly IMongoCollection<AudioTrack> _collection;

    public AudioRepository(IMongoDatabase database)
    {
        _collection = database.GetCollection<AudioTrack>(AudioTrack.CollectionName);
        Log.Information(Constants.DbCollectionInitializedAudioTracks);
    }

    public AudioTrack? FindById(string id)
    {
        return ObjectId.TryParse(id, out var objectId) ? _collection.Find(a => a.Id == objectId).FirstOrDefault() : null;
    }

    public bool NameExists(string name)
    {
        return FindTakenName([name]) is not null;
    }

    public string? FindTakenName(IEnumerable<string> names, ObjectId? except = null)
    {
        var filter = Builders<AudioTrack>.Filter.In(a => a.Name, names);
        if (except is not null)
        {
            filter &= Builders<AudioTrack>.Filter.Ne(a => a.Id, except.Value);
        }

        // Older tracks can have capital letters, from archives and the import. Turkish and English disagree about I and i,
        // and a name that is equal for either of them would confuse people.
        return IgnoringCase.Select(collation => _collection.Find(filter, new FindOptions { Collation = collation }).FirstOrDefault()?.Name)
            .FirstOrDefault(name => name is not null);
    }

    public AudioTrack? FindByNameExact(string name)
    {
        return _collection.Find(a => a.Name == name).FirstOrDefault();
    }

    private async Task<List<AudioTrack>> FindManyAtlas(string searchTerm, long limit, bool getNonGlobals)
    {
        var results = await _collection.Aggregate()
            .Search(
                Builders<AudioTrack>.Search.Compound()
                    .Should(Builders<AudioTrack>.Search.Autocomplete(
                        a => a.Name,
                        searchTerm,
                        fuzzy: new SearchFuzzyOptions {MaxEdits = 1},
                        score: Builders<AudioTrack>.SearchScore.Boost(3)))
                    .Should(Builders<AudioTrack>.Search.Text(
                        a => a.Name,
                        searchTerm,
                        new SearchFuzzyOptions {MaxEdits = 1}))
                    .Should(Builders<AudioTrack>.Search.Autocomplete(
                        a => a.Aliases,
                        searchTerm,
                        fuzzy: new SearchFuzzyOptions {MaxEdits = 1},
                        score: Builders<AudioTrack>.SearchScore.Boost(3)))
                    .Should(Builders<AudioTrack>.Search.Text(
                        a => a.Aliases,
                        searchTerm,
                        new SearchFuzzyOptions {MaxEdits = 1}))
            )
            .Match(GlobalFilter(getNonGlobals))
            .Limit(limit).ToListAsync();
        return results;
    }

    private async Task<List<AudioTrack>> FindManyWithTagAtlas(string searchTerm, string tag, long limit, bool getNonGlobals)
    {
        var results = await _collection.Aggregate()
            .Search(
                Builders<AudioTrack>.Search.Compound()
                    .Should(Builders<AudioTrack>.Search.Autocomplete(
                        a => a.Name,
                        searchTerm,
                        fuzzy: new SearchFuzzyOptions {MaxEdits = 1},
                        score: Builders<AudioTrack>.SearchScore.Boost(3)))
                    .Should(Builders<AudioTrack>.Search.Text(
                        a => a.Name,
                        searchTerm,
                        new SearchFuzzyOptions {MaxEdits = 1}))
            )
            .Match(t => t.Tags.Contains(tag))
            .Match(GlobalFilter(getNonGlobals))
            .Limit(limit).ToListAsync();
        return results;
    }

    public IEnumerable<AudioTrack> FindAllByName(string searchTerm, string? tag = null, bool canGetNonGlobals = false)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return _collection.Find(t => t.Name.Contains(searchTerm)).ToEnumerable();
        }

        return _collection.Find(t => t.Name.Contains(searchTerm) && t.Tags.Contains(tag)).ToEnumerable();
    }

    public Task<List<AudioTrack>> FindMany(string searchQuery, long limit, string? tag = null, bool getNonGlobals = false)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return FindManyAtlas(searchQuery, limit, getNonGlobals);
        }

        return FindManyWithTagAtlas(searchQuery, tag, limit, getNonGlobals);
    }

    public IEnumerable<AudioTrack> All(string? tag = null)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return _collection.Find(FilterDefinition<AudioTrack>.Empty).ToEnumerable();
        }
        else
        {
            return _collection.Find(t => t.Tags.Contains(tag)).ToList();
        }
    }

    public async Task<AudioTrack> Random(string? tag = null, bool getNonGlobals = false)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return await GetTracksQueryable(getNonGlobals).Sample(1).FirstOrDefaultAsync();
        }

        return await GetTracksQueryable(getNonGlobals).Where(t => t.Tags.Contains(tag)).Sample(1).FirstOrDefaultAsync();
    }

    public List<AudioTrack> FindAllWithAllTags(List<string> tags)
    {
        return _collection
            .Find(track => tags.All(tag => track.Tags.Contains(tag))).ToList();
    }

    public List<AudioTrack> GetOrderedByDate(long limit)
    {
        return _collection.Aggregate()
            .SortByDescending(t => t.Id)
            .Limit(limit)
            .ToList();
    }

    public List<AudioTrack> GetOrderedByModified(long limit)
    {
        return _collection.Aggregate()
            .SortByDescending(t => t.LastModifiedAt)
            .Limit(limit)
            .ToList();
    }

    public void Add(AudioTrack audioTrack)
    {
        audioTrack.LastModifiedAt = DateTime.UtcNow;
        _collection.InsertOne(audioTrack);
    }

    public bool Update(AudioTrack audioTrack)
    {
        audioTrack.LastModifiedAt = DateTime.UtcNow;
        var replaceResult = _collection.ReplaceOne(a => a.Id == audioTrack.Id, audioTrack);
        return replaceResult.MatchedCount == 1;
    }

    public void UpdatePrice(AudioTrack audioTrack)
    {
        _collection.UpdateOne(a => a.Id == audioTrack.Id, Builders<AudioTrack>.Update
            .Set(a => a.Price, audioTrack.Price).Set(a => a.LastPriceUpdateAt, audioTrack.LastPriceUpdateAt));
    }

    public AudioTrack? UpdateDetails(ObjectId id, string name, List<string> aliases, List<string> tags, bool isGlobal)
    {
        return _collection.FindOneAndUpdate<AudioTrack>(a => a.Id == id, Builders<AudioTrack>.Update
                .Set(a => a.Name, name).Set(a => a.Aliases, aliases).Set(a => a.Tags, tags).Set(a => a.IsGlobal, isGlobal)
                .Set(a => a.LastModifiedAt, DateTime.UtcNow),
            new FindOneAndUpdateOptions<AudioTrack> { ReturnDocument = ReturnDocument.After });
    }

    public void Delete(ObjectId id)
    {
        _collection.DeleteOne(t => t.Id == id);
    }

    /// <summary>
    ///     Applied before the limit. Filtering afterwards dropped the single best match of a search and reported
    ///     "not found", although the next match was allowed.
    /// </summary>
    private static FilterDefinition<AudioTrack> GlobalFilter(bool getNonGlobals)
    {
        return getNonGlobals ? FilterDefinition<AudioTrack>.Empty : Builders<AudioTrack>.Filter.Eq(t => t.IsGlobal, true);
    }

    private IQueryable<AudioTrack> GetTracksQueryable(bool includeNonGlobals)
    {
        // The condition stays outside the query: the MongoDB driver cannot translate "true || t.IsGlobal", so random
        // plays used to fail.
        var tracks = _collection.AsQueryable();
        return includeNonGlobals ? tracks : tracks.Where(t => t.IsGlobal);
    }
}