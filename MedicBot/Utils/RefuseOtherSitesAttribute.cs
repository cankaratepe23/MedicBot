using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace MedicBot.Utils;

/// <summary>
///     For endpoints that do something. The login cookie is sent with every request a browser makes to this API, so
///     without this, any website or link could play sounds in the name of someone who is logged in.
/// </summary>
/// <remarks>
///     Browsers set these headers themselves and a page cannot change them. Programs do not send them, and are not
///     affected: they have no login cookie either.
/// </remarks>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RefuseOtherSitesAttribute : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var headers = context.HttpContext.Request.Headers;
        var origin = headers.Origin.ToString();
        var site = headers["Sec-Fetch-Site"].ToString();
        var isWebUi = origin == Constants.WebUiOrigin || (origin == Constants.WebUiDevelopmentOrigin &&
            context.HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment());
        var fromOtherSite = site switch
        {
            "cross-site" => !isWebUi,
            "" => origin != "" && !isWebUi,
            _ => false
        };

        // "navigate": the address was opened as a page, for example by clicking a link in a chat.
        if (fromOtherSite || headers["Sec-Fetch-Mode"] == "navigate")
        {
            context.Result = new ObjectResult("This only works from the MedicBot web page.") { StatusCode = StatusCodes.Status403Forbidden };
        }
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
