using MedicBot.Exceptions;
using MedicBot.Model;
using MedicBot.Options;
using MedicBot.Repository;
using MedicBot.Utils;
using Microsoft.Extensions.Options;

namespace MedicBot.Manager;

public class ShareManager : IShareManager
{
    private readonly IShareRepository _shareRepository;
    private readonly IAudioManager _audioManager;
    private readonly string _baseUrl;

    public ShareManager(IShareRepository shareRepository, IAudioManager audioManager, IOptions<ShareLinkOptions> options)
    {
        _shareRepository = shareRepository;
        _audioManager = audioManager;
        _baseUrl = options.Value.BaseUrl.TrimEnd('/');
    }

    public async Task<ShareLinkDto> ShareAsync(string trackId, ulong userId)
    {
        var track = _audioManager.FindVisibleById(trackId, userId) ?? throw new AudioTrackNotFoundException(trackId, true);
        var share = await _shareRepository.GetOrCreateAsync(track.Id, userId);
        return new ShareLinkDto(share.Code, GetUrl(share.Code));
    }

    public async Task<List<ShareDto>> GetSharesAsync(ulong userId)
    {
        var shares = new List<ShareDto>();
        foreach (var share in await _shareRepository.GetByUserAsync(userId))
        {
            if (_audioManager.FindById(share.TrackId.ToString()) is { } track)
            {
                shares.Add(new ShareDto(share.Code, GetUrl(share.Code), track.Id.ToString(), track.Name, share.CreatedAt));
            }
        }

        return shares;
    }

    public async Task<bool> DeleteAsync(string code, ulong userId)
    {
        var share = await _shareRepository.FindAsync(code);
        if (share is null || (share.UserId != userId && userId != Constants.OwnerId))
        {
            return false;
        }

        await _shareRepository.DeleteAsync(code);
        return true;
    }

    public async Task<AudioTrack?> FindTrackAsync(string code)
    {
        var share = await _shareRepository.FindAsync(code);
        return share is null ? null : _audioManager.FindById(share.TrackId.ToString());
    }

    public string GetUrl(string code) => $"{_baseUrl}/s/{code}";
}
