using System;
using Microsoft.AspNetCore.SignalR;

namespace MedicBot.Hub;

public class PlaybackHub : Hub<IPlaybackClient>
{
    // No methods: everything public here can be called by anyone on the internet. The bot sends through IHubContext.
}
