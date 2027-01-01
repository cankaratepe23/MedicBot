using MedicBot.Model;
using MongoDB.Bson;

namespace MedicBot.Repository;

public interface IAudioRepository
{
    AudioTrack? FindById(string id);
    bool NameExists(string name);

    /// <summary>The first of these names that another track has, or null. Capital letters make no difference.</summary>
    string? FindTakenName(IEnumerable<string> names, ObjectId? except = null);
    AudioTrack? FindByNameExact(string name);
    IEnumerable<AudioTrack> FindAllByName(string searchTerm, string? tag = null, bool canGetNonGlobals = false);
    Task<List<AudioTrack>> FindMany(string searchQuery, long limit, string? tag = null, bool getNonGlobals = false);
    IEnumerable<AudioTrack> All(string? tag = null);
    Task<AudioTrack> Random(string? tag = null, bool getNonGlobals = false);
    List<AudioTrack> FindAllWithAllTags(List<string> tags);
    List<AudioTrack> GetOrderedByDate(long limit);
    List<AudioTrack> GetOrderedByModified(long limit);
    void Add(AudioTrack audioTrack);
    bool Update(AudioTrack audioTrack);

    /// <summary>Saves only the price, and does not count as a change of the track.</summary>
    void UpdatePrice(AudioTrack audioTrack);

    /// <summary>Saves only these, because a play can change the price meanwhile. Returns null if the track is gone.</summary>
    AudioTrack? UpdateDetails(ObjectId id, string name, List<string> aliases, List<string> tags, bool isGlobal);
    void Delete(ObjectId id);
}
