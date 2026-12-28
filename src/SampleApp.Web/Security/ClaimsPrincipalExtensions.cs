using System.Globalization;
using System.Security.Claims;

namespace SampleApp.Web.Security;

public static class ClaimsPrincipalExtensions
{
    /// <summary>The signed-in user's id. Throws if called for an anonymous user, which authorization prevents.</summary>
    public static int GetUserId(this ClaimsPrincipal user) =>
        int.Parse(
            user.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new InvalidOperationException("No signed-in user."),
            CultureInfo.InvariantCulture);
}
