using Microsoft.AspNetCore.SignalR;
using Serilog;

namespace MedicBot.Hub;

public static class PlaybackHubExtensions
{
    /// <summary>
    ///     Tells open web pages to load the tracks again. Call it once per operation. The change itself is already saved,
    ///     so nobody waits for this, and a failure is only logged.
    /// </summary>
    public static void NotifyTracksChanged(this IHubContext<PlaybackHub, IPlaybackClient> hubContext)
    {
        _ = SendAsync();

        async Task SendAsync()
        {
            try
            {
                await hubContext.Clients.All.ReceiveTracksChanged();
            }
            catch (Exception e)
            {
                Log.Warning(e, "Could not tell the web pages about changed tracks");
            }
        }
    }
}
