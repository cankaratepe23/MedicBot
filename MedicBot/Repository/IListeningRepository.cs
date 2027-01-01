namespace MedicBot.Repository;

public interface IListeningRepository
{
    bool IsServerOn(ulong guildId);
    bool HasAgreed(ulong userId);
    Task SetServerAsync(ulong guildId, bool isOn);
    Task SetAgreedAsync(ulong userId, bool hasAgreed);
}
