using System;

namespace MedicBot.Hub;

public interface IPlaybackClient
{
    Task ReceiveRecentPlay(string trackId);

    /// <summary>A sound was added, changed or deleted. Not for the price, which changes with every play.</summary>
    Task ReceiveTracksChanged();
}
