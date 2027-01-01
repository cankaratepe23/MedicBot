using System.Security.Authentication;
using System.Security.Claims;

namespace MedicBot.Utils;

public static class ClaimsPrincipalExtensions
{
    /// <summary>The Discord ID of the person who is logged in.</summary>
    public static ulong GetUserId(this ClaimsPrincipal user)
    {
        var claim = user.FindFirst(ClaimTypes.NameIdentifier) ?? throw new InvalidCredentialException();
        return Convert.ToUInt64(claim.Value);
    }
}
