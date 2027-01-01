using MedicBot.Manager;
using MedicBot.Model;
using MedicBot.Utils;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MedicBot.Controller;

[ApiController]
[Route("[controller]")]
public class UserController : ControllerBase
{
    private readonly IUserManager _userManager;
    private readonly IAudioManager _audioManager;
    private readonly IShareManager _shareManager;
    private readonly IProfileManager _profileManager;

    public UserController(IUserManager userManager, IAudioManager audioManager, IShareManager shareManager, IProfileManager profileManager)
    {
        _userManager = userManager;
        _audioManager = audioManager;
        _shareManager = shareManager;
        _profileManager = profileManager;
    }

    [HttpGet("@me/Favorites")]
    [Authorize(Policy = "CombinedPolicy")]
    public IActionResult GetFavorites()
    {
        var userId = User.GetUserId();
        var userFavorites = _userManager.GetFavoriteTrackIds(userId).Select(id => id.ToString());
        return Ok(userFavorites);
    }

    [HttpPost("@me/Favorites/{trackId}")]
    [RefuseOtherSites]
    [Authorize(Policy = "CombinedPolicy")]
    public IActionResult AddFavorite(string trackId)
    {
        var userId = User.GetUserId();
        var track = _audioManager.FindById(trackId);
        if (track == null)
        {
            return NotFound();
        }

        _userManager.AddTrackToFavorites(userId, track);
        return Ok();
    }

    [HttpDelete("@me/Favorites/{trackId}")]
    [RefuseOtherSites]
    [Authorize(Policy = "CombinedPolicy")]
    public IActionResult DeleteFavorite(string trackId)
    {
        var userId = User.GetUserId();
        var track = _audioManager.FindById(trackId);
        if (track == null)
        {
            return NotFound();
        }

        _userManager.RemoveTrackFromFavorites(userId, track);
        return Ok();
    }

    [HttpGet("@me/Balance")]
    [Authorize(Policy = "CombinedPolicy")]
    public async Task<IActionResult> GetBalance()
    {
        var userId = User.GetUserId();
        var userBalance = await _userManager.GetPointsByIdAsync(userId);
        return Ok(userBalance);
    }

    [HttpGet("@me")]
    [Authorize(Policy = "CombinedPolicy")]
    [ProducesResponseType(typeof(ProfileDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetProfile()
    {
        try
        {
            return Ok(await _profileManager.GetAsync(User.GetUserId()));
        }
        catch (Exception e)
        {
            return this.Failed(e);
        }
    }

    [HttpGet("@me/Shares")]
    [Authorize(Policy = "CombinedPolicy")]
    [ProducesResponseType(typeof(IEnumerable<ShareDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetShares()
    {
        try
        {
            return Ok(await _shareManager.GetSharesAsync(User.GetUserId()));
        }
        catch (Exception e)
        {
            return this.Failed(e);
        }
    }
}
