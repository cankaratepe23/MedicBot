using MedicBot.Manager;
using MedicBot.Utils;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MedicBot.Controller;

[ApiController]
[Route("[controller]")]
public class ShareController : ControllerBase
{
    private readonly IShareManager _shareManager;

    public ShareController(IShareManager shareManager)
    {
        _shareManager = shareManager;
    }

    [HttpDelete("{code}")]
    [RefuseOtherSites]
    [Authorize(Policy = "CombinedPolicy")]
    public async Task<IActionResult> Delete(string code)
    {
        try
        {
            return await _shareManager.DeleteAsync(code, User.GetUserId()) ? NoContent() : NotFound("This link does not exist.");
        }
        catch (Exception e)
        {
            return this.Failed(e);
        }
    }
}
