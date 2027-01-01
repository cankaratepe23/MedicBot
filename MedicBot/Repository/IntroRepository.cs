using MedicBot.Model;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MedicBot.Repository;

public class IntroRepository(IMongoDatabase database) : IIntroRepository
{
    private readonly IMongoCollection<IntroServer> _servers = database.GetCollection<IntroServer>(IntroServer.CollectionName);
    private readonly IMongoCollection<UserIntro> _intros = database.GetCollection<UserIntro>(UserIntro.CollectionName);

    public Task<bool> IsServerOnAsync(ulong guildId) => _servers.Find(s => s.Id == guildId).AnyAsync();

    public Task SetServerAsync(ulong guildId, bool isOn)
    {
        return isOn
            ? _servers.ReplaceOneAsync(s => s.Id == guildId, new IntroServer { Id = guildId, Since = DateTime.UtcNow }, new ReplaceOptions { IsUpsert = true })
            : _servers.DeleteOneAsync(s => s.Id == guildId);
    }

    public async Task<string?> GetTrackIdAsync(ulong userId) =>
        (await _intros.Find(i => i.Id == userId).FirstOrDefaultAsync())?.TrackId.ToString();

    public Task SetTrackAsync(ulong userId, string trackId) => _intros.ReplaceOneAsync(i => i.Id == userId,
        new UserIntro { Id = userId, TrackId = new ObjectId(trackId) }, new ReplaceOptions { IsUpsert = true });

    public Task RemoveTrackAsync(ulong userId) => _intros.DeleteOneAsync(i => i.Id == userId);
}
