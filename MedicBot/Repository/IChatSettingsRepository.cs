using MedicBot.Model;

namespace MedicBot.Repository;

public interface IChatSettingsRepository
{
    Task<ChatSettings> GetAsync(ulong guildId);

    /// <summary>Changes the settings of a server. Changes wait for each other, so limits can be checked inside.</summary>
    Task ChangeAsync(ulong guildId, Func<ChatSettings, ChatSettings> change);
}
