using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using MillPulse.Api.Data;

namespace MillPulse.Api.Users;

/// <summary>Puts the user's role and display name in the sign-in cookie, so most requests need no database lookup.</summary>
public sealed class UserClaimsFactory(UserManager<User> users, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<User>(users, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(User user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(ClaimTypes.Role, user.Role.ToString()));
        identity.AddClaim(new Claim(ClaimNames.DisplayName, user.DisplayName));
        if (user.IsDemo)
        {
            identity.AddClaim(new Claim(ClaimNames.Demo, "true"));
        }

        return identity;
    }
}
