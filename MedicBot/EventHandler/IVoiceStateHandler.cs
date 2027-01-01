using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;

namespace MedicBot.EventHandler;

public interface IVoiceStateHandler
{
    Task DiscordOnVoiceStateUpdated(DiscordClient sender, VoiceStateUpdatedEventArgs e);
    void StartTracking();
    void StopTracking();
    void ReloadTracking();
    void TrackerUserAddPoints(DiscordUser user);
    Task TrackerUserAddPointsAsync(ulong userId);
}
