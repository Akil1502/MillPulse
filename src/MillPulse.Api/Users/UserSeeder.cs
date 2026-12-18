using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MillPulse.Api.Data;
using MillPulse.Core.Users;

namespace MillPulse.Api.Users;

/// <summary>Creates the demo accounts and the first manager, if configured. Runs at startup, under the start-up lock.</summary>
public static partial class UserSeeder
{
    /// <summary>One demo account per role, named like people on a Tamil Nadu mill floor.</summary>
    private static readonly (string UserName, string DisplayName, Role Role)[] DemoAccounts =
    [
        ("demo-operator", "Kavitha", Role.Operator),
        ("demo-maintenance", "Murugan", Role.Maintenance),
        ("demo-supervisor", "Senthil", Role.Supervisor),
        ("demo-manager", "Lakshmi", Role.Manager),
    ];

    public static async Task SeedAsync(IServiceProvider services, ILogger logger, CancellationToken cancellationToken)
    {
        var options = services.GetRequiredService<IOptions<AuthOptions>>().Value;
        var users = services.GetRequiredService<UserManager<User>>();
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow().ToUniversalTime();

        if (options.Demo)
        {
            foreach (var (userName, displayName, role) in DemoAccounts)
            {
                if (await users.FindByNameAsync(userName) is null)
                {
                    // Demo accounts sign in only with the demo button; nobody knows this password.
                    var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
                    var demo = new User { UserName = userName, DisplayName = displayName, Role = role, IsDemo = true, CreatedAt = now };
                    Check(await users.CreateAsync(demo, password), userName);
                }
            }
        }

        if (options.Bootstrap is { UserName: { Length: > 0 } name, Password: { Length: > 0 } secret } bootstrap
            && !await users.Users.AnyAsync(u => u.Role == Role.Manager && !u.IsDemo, cancellationToken))
        {
            var manager = new User
            {
                UserName = name,
                DisplayName = bootstrap.DisplayName ?? name,
                Role = Role.Manager,
                CreatedAt = now,
                LockoutEnabled = true,
            };
            Check(await users.CreateAsync(manager, secret), name);
            LogBootstrapped(logger, name);
        }
    }

    private static void Check(IdentityResult result, string userName)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Could not create the account '{userName}': {string.Join(" ", result.Errors.Select(e => e.Description))}");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Created the first manager account '{UserName}' from configuration; remove the password from configuration now")]
    private static partial void LogBootstrapped(ILogger logger, string userName);
}
