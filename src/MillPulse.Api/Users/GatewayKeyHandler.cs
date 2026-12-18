using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace MillPulse.Api.Users;

/// <summary>
/// Authenticates the machine gateway (the simulator) by a shared key in the X-Gateway-Key header. The gateway is a
/// service, not a person, so it gets one narrow role: reading the machine list it publishes telemetry for.
/// </summary>
public sealed class GatewayKeyHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptionsMonitor<GatewayOptions> gateway) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Gateway";
    public const string Header = "X-Gateway-Key";
    public const string GatewayRole = "Gateway";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var expected = gateway.CurrentValue.Key;
        if (string.IsNullOrEmpty(expected) || !Request.Headers.TryGetValue(Header, out var sent))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        // Compare in constant time, so the response time says nothing about how much of the key was right.
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(sent.ToString()), Encoding.UTF8.GetBytes(expected)))
        {
            return Task.FromResult(AuthenticateResult.Fail("Wrong gateway key."));
        }

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "gateway"), new Claim(ClaimTypes.Role, GatewayRole)], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}
