using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MillPulse.Api.Data;
using MillPulse.Core.Users;

namespace MillPulse.Api.Tests;

/// <summary>
/// Signs a test request in as the demo account of the role named in the X-Test-Role header, through the same claims
/// a real session carries. Requests without the header use the real cookie sign-in.
/// </summary>
public sealed class TestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string ForwardingScheme = "TestOrCookie";
    public const string Header = "X-Test-Role";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Enum.TryParse<Role>(Request.Headers[Header].ToString(), ignoreCase: true, out var role))
        {
            return AuthenticateResult.NoResult();
        }

        var services = Context.RequestServices;
        var user = await services.GetRequiredService<MillDbContext>().Users.AsNoTracking()
            .SingleAsync(u => u.IsDemo && u.Role == role);
        var principal = await services.GetRequiredService<IUserClaimsPrincipalFactory<User>>().CreateAsync(user);
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }
}
