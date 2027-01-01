using Lavalink4NET.Players;
using Lavalink4NET.Players.Queued;
using Lavalink4NET.Protocol.Models.Filters;
using Lavalink4NET.Protocol.Requests;
using MedicBot.Model;

namespace MedicBot.Manager;

/// <summary>A Lavalink player that can play a sound with an effect.</summary>
/// <remarks>
///     Lavalink4NET sends filters and sounds in separate requests, so an effect could reach the wrong sound. Lavalink itself
///     takes both in one request and sets the filters before it starts the sound, so the effect is there from the beginning.
/// </remarks>
public sealed class SoundPlayer(IPlayerProperties<SoundPlayer, LavalinkPlayerOptions> properties) : LavalinkPlayer(properties)
{
    public static readonly PlayerFactory<SoundPlayer, LavalinkPlayerOptions> Factory =
        PlayerFactory.Create<SoundPlayer, LavalinkPlayerOptions>(p => new SoundPlayer(p));

    private volatile bool _hasUsedEffects;

    /// <summary>True from the moment a sound is asked for until it ends.</summary>
    public bool IsPlaying => CurrentItem is not null;

    public ValueTask PlayFileAsync(FileInfo file, SoundEffect? effect) =>
        PlayAsync(new TrackReference(file.FullName), effect);

    public ValueTask PlayAsync(TrackReference track, SoundEffect? effect) => PlayAsync(new TrackQueueItem(track), effect, default);

    // Every other way to play ends here, so a sound without an effect is always normal.
    public override ValueTask PlayAsync(ITrackQueueItem trackQueueItem, TrackPlayProperties properties = default,
        CancellationToken cancellationToken = default) => PlayAsync(trackQueueItem, null, properties, cancellationToken);

    private async ValueTask PlayAsync(ITrackQueueItem trackQueueItem, SoundEffect? effect, TrackPlayProperties properties,
        CancellationToken cancellationToken = default)
    {
        var previousItem = CurrentItem;
        try
        {
            if (effect is null && !_hasUsedEffects)
            {
                await base.PlayAsync(trackQueueItem, properties, cancellationToken);
                return;
            }

            // Filters stay until they are replaced, so from now on every sound says which ones it wants.
            _hasUsedEffects = true;
            CurrentItem = trackQueueItem;
            var request = new PlayerUpdateProperties { Filters = effect?.Filters ?? new PlayerFilterMapModel() };
            if (trackQueueItem.Reference.IsPresent)
            {
                request.TrackData = (await trackQueueItem.Reference.Track.GetPlayableTrackAsync(cancellationToken)).ToString();
            }
            else
            {
                request.Identifier = trackQueueItem.Reference.Identifier;
            }

            if (properties.StartPosition is { } start)
            {
                request.Position = start;
            }

            if (properties.EndTime is { } end)
            {
                request.EndTime = end;
            }

            // Without this, a sound that comes after leaving makes Lavalink create a new player, which keeps the filters.
            EnsureNotDestroyed();
            await ApiClient.UpdatePlayerAsync(SessionId, GuildId, request, cancellationToken);
        }
        catch
        {
            // It did not start, so it will not end either.
            CurrentItem = previousItem;
            throw;
        }
    }
}
