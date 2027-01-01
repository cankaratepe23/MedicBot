using System.Globalization;
using MedicBot.Exceptions;
using MedicBot.Manager;
using MedicBot.Utils;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Serilog;
using MedicBot.Model;

namespace MedicBot.Controller;

[ApiController]
[Route("[controller]")]
public class AudioController : ControllerBase
{
    private readonly IAudioManager _audioManager;
    private readonly IUserManager _userManager;
    private readonly ITokenManager _tokenManager;
    private readonly IShareManager _shareManager;

    public AudioController(IAudioManager audioManager, IUserManager userManager, ITokenManager tokenManager, IShareManager shareManager)
    {
        _audioManager = audioManager;
        _userManager = userManager;
        _tokenManager = tokenManager;
        _shareManager = shareManager;
    }

    [HttpGet("JoinGuild/{guildId}")]
    [RefuseOtherSites]
    [Authorize(Policy = "CombinedPolicy")]
    public async Task<IActionResult> JoinGuild(ulong guildId)
    {
        try
        {
            await _audioManager.JoinGuildIdAsync(guildId, User.GetUserId());
        }
        catch (UnauthorizedException e)
        {
            return this.Failed(e);
        }
        catch (Exception e)
        {
            return BadRequest(e.Message);
        }

        return Ok();
    }

    [HttpGet("JoinChannel/{channelId}")]
    [RefuseOtherSites]
    [Authorize(Policy = "CombinedPolicy")]
    public async Task<IActionResult> JoinChannel(ulong channelId)
    {
        try
        {
            await _audioManager.JoinChannelIdAsync(channelId, User.GetUserId());
        }
        catch (UnauthorizedException e)
        {
            return this.Failed(e);
        }
        catch (Exception e)
        {
            return BadRequest(e.Message);
        }

        return Ok();
    }

    [HttpGet("Leave/{guildId}")]
    [RefuseOtherSites]
    [Authorize(Policy = "CombinedPolicy")]
    public async Task<IActionResult> Leave(ulong guildId)
    {
        try
        {
            await _audioManager.LeaveAsync(guildId, User.GetUserId());
        }
        catch (UnauthorizedException e)
        {
            return this.Failed(e);
        }
        catch (Exception e)
        {
            return BadRequest(e.Message);
        }

        return Ok();
    }

    [HttpGet("Play/{guildId}")]
    [RefuseOtherSites]
    [Authorize(Policy = "CombinedPolicy")]
    public async Task<IActionResult> Play(ulong guildId, [FromQuery] string audioNameOrId,
        [FromQuery] bool searchById = false, [FromQuery] string? effect = null)
    {
        var soundEffect = string.IsNullOrWhiteSpace(effect) ? null : SoundEffect.Find(effect);
        if (soundEffect is null && !string.IsNullOrWhiteSpace(effect))
        {
            return BadRequest($"Unknown effect. Use one of these: {string.Join(", ", SoundEffect.All.Select(e => e.Name))}.");
        }

        var userId = User.GetUserId();
        int priceUsed = -1;
        Log.Debug("User's ID is: {UserId}", userId);
        try
        {
            priceUsed = await _audioManager.PlayAsync(audioNameOrId, guildId, userId, searchById, soundEffect);
        }
        catch (AudioTrackNotFoundException e)
        {
            return NotFound(e.Message);
        }
        catch (UnauthorizedException e)
        {
            return StatusCode(StatusCodes.Status403Forbidden, e.InnerException?.Message ?? e.Message);
        }
        catch (Exception e)
        {
            // Like the other endpoints here. Unhandled, this was a 500 without an explanation or a log entry.
            Log.Error(e, "Play through the API failed for {UserId} with input {Input}", userId, audioNameOrId);
            return BadRequest(e.Message);
        }

        return Ok(priceUsed);
    }

    [HttpGet("Recents")]
    [Authorize(Policy = "CombinedPolicy")]
    public IActionResult Recents()
    {
        try
        {
            var userId = User.GetUserId();
            var userFavoriteTracks = _userManager.GetFavoriteTrackIds(userId);
            var recentTracks = _audioManager.GetRecentAudioTracks(userId)
                                            .Select(t => new RecentAudioTrackDto
                                            {
                                                AudioTrackDto = t.AudioTrack is null ? null : ToEnrichedDto(t.AudioTrack, userId, userFavoriteTracks.Contains(t.AudioTrack.Id)),
                                                Order = t.Count
                                            });
            return Ok(recentTracks);
        }
        catch (Exception e)
        {
            return BadRequest(e.Message);
        }
    }

    [HttpGet("Frequent")]
    [Authorize(Policy = "CombinedPolicy")]
    [ProducesResponseType(typeof(IEnumerable<AudioTrackDto>), StatusCodes.Status200OK)]
    public IActionResult Frequent()
    {
        try
        {
            var userId = User.GetUserId();
            var userFavoriteTracks = _userManager.GetFavoriteTrackIds(userId);
            return Ok(_audioManager.GetFrequentlyUsedTracks(userId)
                                   .Select(t => ToEnrichedDto(t.AudioTrack!, userId, userFavoriteTracks.Contains(t.AudioTrack!.Id))));
        }
        catch (Exception e)
        {
            return this.Failed(e);
        }
    }

    [HttpGet("Search")]
    [Authorize(Policy = "CombinedPolicy")]
    public async Task<IActionResult> Search([FromQuery] string q, [FromQuery] int limit = 10, [FromQuery] bool enriched = false)
    {
        var userId = User.GetUserId();
        
        limit = Math.Clamp(limit, 1, 30);
        
        try
        {
            var results = await _audioManager.FindAsync(q, limit, null, userId);
            
            if (enriched)
            {
                var userFavoriteTracks = _userManager.GetFavoriteTrackIds(userId);
                var enrichedResults = results.Select(t => ToEnrichedDto(t, userId, userFavoriteTracks.Contains(t.Id)));
                return Ok(enrichedResults);
            }
            
            return Ok(results.Select(t => t.ToDto()));
        }
        catch (Exception e)
        {
            return BadRequest(e.Message);
        }
    }

    [HttpGet]
    [Authorize(Policy = "CombinedPolicy")]
    public async Task<IActionResult> Get([FromQuery] bool? enriched)
    {
        var userId = User.GetUserId();
        try
        {
            if (enriched != null && enriched.Value)
            {
                var userFavoriteTracks = _userManager.GetFavoriteTrackIds(userId);
                var allTracksToEnrich = await _audioManager.FindAsync(string.Empty, userId: userId);
                var allTrackDtosEnriched = allTracksToEnrich.Select(t => ToEnrichedDto(t, userId, userFavoriteTracks.Contains(t.Id)));
                return Ok(allTrackDtosEnriched);
            }
            
            var lastUpdate = _audioManager.GetLatestUpdateTime();

            // The header only has whole seconds, so a second change right after the first would look like none. A list that
            // changed just now is sent without it, and the browser asks for all of it next time.
            if (DateTimeOffset.UtcNow - lastUpdate > TimeSpan.FromSeconds(3))
            {
                Response.Headers.LastModified = lastUpdate.ToHttpDate();
            }

            Response.Headers.CacheControl = "no-cache";

            if (Request.Headers.IfModifiedSince.Count != 0)
            {
                var ifModifiedSinceStr = Request.Headers.IfModifiedSince[0];
                if (!string.IsNullOrEmpty(ifModifiedSinceStr))
                {
                    var ifModifiedSince = DateTimeOffset.ParseExact(ifModifiedSinceStr, "r", CultureInfo.InvariantCulture);
                    if (ifModifiedSince >= lastUpdate.AddTicks(-(lastUpdate.Ticks % TimeSpan.TicksPerSecond)))
                    {
                        return StatusCode(304);
                    }
                }
            }

            var allTracks = await _audioManager.FindAsync(string.Empty, userId: userId);
            return Ok(allTracks.Select(t => t.ToDto()));
        }
        catch (Exception e)
        {
            return BadRequest(e.Message);
        }
    }

    [HttpGet("{audioId}")]
    [HttpHead("{audioId}")]
    [Authorize(Policy = "SharedAudioPolicy")]
    public IActionResult Get(string audioId, [FromQuery] bool download = false)
    {
        try
        {
            // Whoever has a share token may hear its sound, without being anybody.
            var track = User.HasClaim(TokenManager.SharedAudioClaim, audioId)
                ? _audioManager.FindById(audioId)
                : _audioManager.FindVisibleById(audioId, User.GetUserId());
            return this.SoundFile(track ?? throw new AudioTrackNotFoundException(audioId, true), download);
        }
        catch (Exception e)
        {
            return this.Failed(e);
        }
    }

    // Without parameters: for those, ASP.NET would read the whole form first, with its own limits and error texts.
    [HttpPost]
    [RefuseOtherSites]
    [RequestSizeLimit(UploadForm.MaxRequestBytes)]
    [Authorize(Policy = "CombinedPolicy")]
    [ProducesResponseType(typeof(AudioTrackDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> Add()
    {
        try
        {
            var userId = User.GetUserId();
            _audioManager.ThrowIfCantAdd(userId);
            using var form = await UploadForm.ReadAsync(Request, HttpContext.RequestAborted);
            var track = await _audioManager.AddFileAsync(form.FilePath, form.Name, form.Aliases, form.Tags, userId);
            return Created($"/Audio/{track.Id}", ToEnrichedDto(track, userId, false));
        }
        catch (Exception e)
        {
            return this.Failed(e);
        }
    }

    [HttpPost("{audioId}/Details")]
    [RefuseOtherSites]
    [Authorize(Policy = "CombinedPolicy")]
    [ProducesResponseType(typeof(AudioTrackDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> ChangeDetails(string audioId, [FromForm] string? name, [FromForm] List<string?>? aliases, [FromForm] List<string?>? tags,
        [FromForm] bool? isGlobal)
    {
        try
        {
            var userId = User.GetUserId();
            var track = await _audioManager.ChangeDetailsAsync(audioId, name, aliases, tags, isGlobal, userId);
            return Ok(ToEnrichedDto(track, userId, _userManager.GetFavoriteTrackIds(userId).Contains(track.Id)));
        }
        catch (Exception e)
        {
            return this.Failed(e);
        }
    }

    [HttpDelete("{audioId}")]
    [RefuseOtherSites]
    [Authorize(Policy = "CombinedPolicy")]
    public async Task<IActionResult> Delete(string audioId)
    {
        try
        {
            await _audioManager.DeleteByIdAsync(audioId, User.GetUserId());
            return NoContent();
        }
        catch (Exception e)
        {
            return this.Failed(e);
        }
    }

    [HttpPost("{audioId}/Share")]
    [RefuseOtherSites]
    [Authorize(Policy = "CombinedPolicy")]
    [ProducesResponseType(typeof(ShareLinkDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Share(string audioId)
    {
        try
        {
            return Ok(await _shareManager.ShareAsync(audioId, User.GetUserId()));
        }
        catch (Exception e)
        {
            return this.Failed(e);
        }
    }

    [HttpGet("{audioId}/ShareToken")]
    [Authorize(Policy = "CombinedPolicy")]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    public IActionResult ShareToken(string audioId)
    {
        try
        {
            if (_audioManager.FindVisibleById(audioId, User.GetUserId()) is null)
            {
                return NotFound($"No track was found with ID: {audioId}");
            }
        }
        catch (Exception e)
        {
            return BadRequest(e.Message);
        }

        Response.Headers.CacheControl = "no-store";
        return Ok(_tokenManager.GenerateShareToken(audioId));
    }

    private AudioTrackDto ToEnrichedDto(AudioTrack track, ulong userId, bool isFavorite)
    {
        return track.ToDto().Enrich(isFavorite, _audioManager.CanEdit(track, userId), _audioManager.CanDelete(track, userId));
    }
}
