using MedicBot.Model;
using MongoDB.Bson;

namespace MedicBot.Repository;

public interface IShareRepository
{
    Task<Share?> FindAsync(string code);
    Task<Share> GetOrCreateAsync(ObjectId trackId, ulong userId);
    Task<List<Share>> GetByUserAsync(ulong userId);
    Task DeleteAsync(string code);
    Task DeleteByTrackAsync(ObjectId trackId);
}
