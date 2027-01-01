namespace MedicBot.Repository;

public interface IIntroRepository
{
    Task<bool> IsServerOnAsync(ulong guildId);
    Task SetServerAsync(ulong guildId, bool isOn);

    /// <summary>The ID of the track a person chose, or null.</summary>
    Task<string?> GetTrackIdAsync(ulong userId);

    Task SetTrackAsync(ulong userId, string trackId);
    Task RemoveTrackAsync(ulong userId);
}
