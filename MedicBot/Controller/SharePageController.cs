using System.Security.Cryptography;
using MedicBot.Manager;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Serilog;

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
        var nonce = RandomNumberGenerator.GetHexString(32);
        Response.Headers.CacheControl = "no-cache";
        Response.Headers.ContentSecurityPolicy =
            $"default-src 'none'; media-src 'self'; img-src data:; style-src 'nonce-{nonce}'; script-src 'nonce-{nonce}'; " +
            "base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        HideFromSearchEngines();

        try
        {
            if (await _shareManager.FindTrackAsync(code) is not { } track)
            {
                return Html(SharePage.RenderNotFound(nonce), StatusCodes.Status404NotFound);
            }

            // A relative address counts from the last slash, and the page opens with one at the end too.
            var audioPath = Request.Path.Value!.EndsWith('/') ? "audio" : $"{code}/audio";
            return Html(SharePage.Render(track.Name, audioPath, _shareManager.GetUrl(code), nonce), StatusCodes.Status200OK);
        }
        catch (Exception e)
        {
            Log.Error(e, "Could not show the page of a share link");
            return Html(SharePage.RenderProblem(nonce), StatusCodes.Status500InternalServerError);
        }
    }

    private static ContentResult Html(string content, int status)
    {
        return new ContentResult { Content = content, ContentType = "text/html; charset=utf-8", StatusCode = status };
    }

    [HttpGet("audio")]
    [HttpHead("audio")]
    public async Task<IActionResult> Audio(string code, [FromQuery] bool download = false)
    {
        HideFromSearchEngines();
        try
        {
            return await _shareManager.FindTrackAsync(code) is { } track ? this.SoundFile(track, download) : NotFound("This link does not work any more.");
        }
        catch (Exception e)
        {
            return this.Failed(e);
        }
    }

    private void HideFromSearchEngines() => Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
}
