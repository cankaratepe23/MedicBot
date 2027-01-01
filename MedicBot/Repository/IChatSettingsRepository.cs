using MedicBot.Model;

namespace MedicBot.Repository;

public interface IChatSettingsRepository
{
    /// <exception cref="MongoDB.Driver.MongoException">If the settings could not be read.</exception>
    /// <exception cref="TimeoutException">If the database does not answer.</exception>
    Task<ChatSettings> GetAsync(ulong guildId);

    /// <summary>For ordinary messages: returns null if the settings can't be read, or not soon.</summary>
    Task<ChatSettings?> GetIfKnownAsync(ulong guildId);

    /// <summary>Changes the settings of a server. Changes wait for each other, so limits can be checked inside.</summary>
    Task ChangeAsync(ulong guildId, Func<ChatSettings, ChatSettings> change);
}
