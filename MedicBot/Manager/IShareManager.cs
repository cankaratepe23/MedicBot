using MedicBot.Model;

namespace MedicBot.Manager;

public interface IShareManager
{
    /// <summary>The same person always gets the same link for a track.</summary>
    Task<ShareLinkDto> ShareAsync(string trackId, ulong userId);

    /// <summary>Newest first. Without tracks that were deleted.</summary>
    Task<List<ShareDto>> GetSharesAsync(ulong userId);

    /// <summary>Returns false if there is no such link, or it belongs to someone else.</summary>
    Task<bool> DeleteAsync(string code, ulong userId);

    /// <summary>The track behind a link. Returns null if the link does not work any more.</summary>
    Task<AudioTrack?> FindTrackAsync(string code);

    string GetUrl(string code);
}
