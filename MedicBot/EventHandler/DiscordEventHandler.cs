using DSharpPlus;
using DSharpPlus.EventArgs;

namespace MedicBot.EventHandler;

/// <summary>
///     DSharpPlus v5 event entry point. Forwards to the singleton <see cref="IVoiceStateHandler" />, which keeps the
///     point-tracking state; this class itself is created per event.
/// </summary>
public sealed class DiscordEventHandler :
    IEventHandler<VoiceStateUpdatedEventArgs>,
    IEventHandler<GuildDownloadCompletedEventArgs>
{
    private readonly IVoiceStateHandler _voiceStateHandler;

    public DiscordEventHandler(IVoiceStateHandler voiceStateHandler)
    {
        _voiceStateHandler = voiceStateHandler;
    }

    public async Task HandleEventAsync(DiscordClient sender, VoiceStateUpdatedEventArgs eventArgs)
    {
        await _voiceStateHandler.DiscordOnVoiceStateUpdated(sender, eventArgs);
    }

    public Task HandleEventAsync(DiscordClient sender, GuildDownloadCompletedEventArgs eventArgs)
    {
        _voiceStateHandler.StartTracking();
        return Task.CompletedTask;
    }
}
