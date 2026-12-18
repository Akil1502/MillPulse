using System.Security.Claims;
using MillPulse.Core.Users;

namespace MillPulse.Api.Users;

public static class ClaimNames
{
    public const string DisplayName = "millpulse:name";
    public const string Demo = "millpulse:demo";
}

public static class CurrentUser
{
    /// <summary>The signed-in user's id, or null for a service (the gateway) or nobody.</summary>
    public static int? UserId(this ClaimsPrincipal principal) =>
        int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public static string DisplayName(this ClaimsPrincipal principal) =>
        principal.FindFirstValue(ClaimNames.DisplayName) ?? principal.Identity?.Name ?? "someone";

    public static Role? Role(this ClaimsPrincipal principal) =>
        Enum.TryParse<Role>(principal.FindFirstValue(ClaimTypes.Role), out var role) ? role : null;

    public static bool IsDemo(this ClaimsPrincipal principal) => principal.HasClaim(ClaimNames.Demo, "true");

    /// <summary>A demo session on the public demo (<see cref="AuthOptions.PublicDemo"/>), which anyone can open.</summary>
    public static bool IsPublicDemo(this ClaimsPrincipal principal, AuthOptions options) =>
        options.PublicDemo && principal.IsDemo();
}
