using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;

namespace MedicBot.Harness;

/// <summary>The cookie that the bot sets after a login through Discord, made with the bot's own keys.</summary>
public static class LoginCookie
{
    public const string Name = ".AspNetCore.Cookies";

    public static string Create(BotProcess bot, FakeUser user, DateTimeOffset issued, TimeSpan lifetime)
    {
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())], "Discord");
        var properties = new AuthenticationProperties { IssuedUtc = issued, ExpiresUtc = issued + lifetime };
        return Format(bot).Protect(new AuthenticationTicket(new ClaimsPrincipal(identity), properties, CookieAuthenticationDefaults.AuthenticationScheme));
    }

    public static AuthenticationTicket? Read(BotProcess bot, string value) => Format(bot).Unprotect(value);

    private static TicketDataFormat Format(BotProcess bot)
    {
        var provider = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(bot.Folder, "profile")), b => b.SetApplicationName(bot.Folder + Path.DirectorySeparatorChar));
        return new TicketDataFormat(provider.CreateProtector("Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationMiddleware",
            CookieAuthenticationDefaults.AuthenticationScheme, "v2"));
    }
}
