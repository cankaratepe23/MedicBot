using System.Security.Cryptography;
using MedicBot.Manager;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MedicBot.Controller;

/// <summary>What people see who open a share link. Public: they have no login, and usually do not know the bot.</summary>
[ApiController]
[AllowAnonymous]
[Route("s/{code}")]
public class SharePageController : ControllerBase
{
    private readonly IShareManager _shareManager;

    public SharePageController(IShareManager shareManager)
    {
        _shareManager = shareManager;
    }

    [HttpGet]
    [HttpHead]
    public async Task<IActionResult> Page(string code)
    {
        var track = await _shareManager.FindTrackAsync(code);
        var nonce = RandomNumberGenerator.GetHexString(32);
        Response.Headers.CacheControl = "no-cache";
        Response.Headers.ContentSecurityPolicy =
            $"default-src 'none'; media-src 'self'; img-src data:; style-src 'nonce-{nonce}'; script-src 'nonce-{nonce}'; " +
            "base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        HideFromSearchEngines();

        // A relative address counts from the last slash, and the page opens with one at the end too.
        var audioPath = Request.Path.Value!.EndsWith('/') ? "audio" : $"{code}/audio";
        return new ContentResult
        {
            Content = track is null ? SharePage.RenderNotFound(nonce) : SharePage.Render(track.Name, audioPath, _shareManager.GetUrl(code), nonce),
            ContentType = "text/html; charset=utf-8",
            StatusCode = track is null ? StatusCodes.Status404NotFound : StatusCodes.Status200OK
        };
    }

    [HttpGet("audio")]
    [HttpHead("audio")]
    public async Task<IActionResult> Audio(string code, [FromQuery] bool download = false)
    {
        HideFromSearchEngines();
        return await _shareManager.FindTrackAsync(code) is { } track ? this.SoundFile(track, download) : NotFound("This link does not work any more.");
    }

    private void HideFromSearchEngines() => Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
}
