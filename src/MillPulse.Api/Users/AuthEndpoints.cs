using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MillPulse.Api.Data;
using MillPulse.Core.Users;

namespace MillPulse.Api.Users;

public sealed record SignInRequest([Required, StringLength(40)] string UserName, [Required, StringLength(200)] string Password);

public sealed record DemoSignInRequest(Role Role);

/// <param name="Permissions">What this user may do; the browser shows only those actions. The API checks them anyway.</param>
/// <param name="PublicDemo">A demo session on the public demo: it cannot change accounts or write free text.</param>
public sealed record MeDto(
    int Id, string UserName, string DisplayName, Role Role, bool IsDemo, IReadOnlyList<Permission> Permissions, bool PublicDemo);

public sealed record DemoAccountDto(Role Role, string DisplayName);

public sealed record AuthConfigDto(bool Demo, IReadOnlyList<DemoAccountDto> DemoAccounts);

/// <summary>
/// Sign-in with a username and password, kept in an HttpOnly, SameSite=Strict cookie: the browser sends it with
/// every request to the API and the hub, and page scripts cannot read it. There is no sign-up: a manager creates
/// accounts.
/// </summary>
public static class AuthEndpoints
{
    public const string RateLimitPolicy = "sign-in";

    /// <summary>One message for every failure, so the response never says whether an account exists.</summary>
    private const string WrongCredentials = "Wrong username or password. After five wrong tries an account waits five minutes.";

    private static readonly PasswordHasher<User> Hasher = new();
    private static readonly User NoOne = new() { DisplayName = "no one", UserName = "no-one" };
    private static readonly Lazy<string> NoOnesHash = new(() => Hasher.HashPassword(NoOne, Guid.NewGuid().ToString()));

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Sign-in");

        auth.MapGet("/config", ConfigAsync).AllowAnonymous()
            .WithSummary("Whether demo accounts are offered, and which.");
        auth.MapPost("/sign-in", SignInAsync).AllowAnonymous().RequireRateLimiting(RateLimitPolicy)
            .WithSummary("Signs in with a username and password and sets the session cookie.");
        auth.MapPost("/demo", DemoSignInAsync).AllowAnonymous().RequireRateLimiting(RateLimitPolicy)
            .WithSummary("Signs in as the demo account of a role. Only when demo accounts are switched on.");
        auth.MapPost("/sign-out", SignOutAsync).AllowAnonymous()
            .WithSummary("Ends the session.");
        auth.MapGet("/me", (ClaimsPrincipal user, IOptions<AuthOptions> options) => TypedResults.Ok(Me(user, options.Value)))
            .WithSummary("The signed-in user, with what they may do.");

        return app;
    }

    internal static MeDto Me(ClaimsPrincipal user, AuthOptions options)
    {
        var role = user.Role() ?? Role.Operator;
        return new MeDto(
            user.UserId() ?? 0,
            user.Identity?.Name ?? "",
            user.DisplayName(),
            role,
            user.IsDemo(),
            [.. Permissions.Of(role).Order()],
            user.IsPublicDemo(options));
    }

    private static async Task<Ok<AuthConfigDto>> ConfigAsync(MillDbContext db, IOptions<AuthOptions> options, CancellationToken cancellationToken)
    {
        if (!options.Value.Demo)
        {
            return TypedResults.Ok(new AuthConfigDto(false, []));
        }

        var accounts = await db.Users.AsNoTracking()
            .Where(u => u.IsDemo && u.IsActive)
            .OrderBy(u => u.Role)
            .Select(u => new DemoAccountDto(u.Role, u.DisplayName))
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(new AuthConfigDto(true, accounts));
    }

    private static async Task<Results<Ok<MeDto>, ProblemHttpResult>> SignInAsync(
        SignInRequest request, UserManager<User> users, SignInManager<User> signIn, MillDbContext db, TimeProvider time,
        IOptions<AuthOptions> options)
    {
        var now = time.GetUtcNow();
        var user = await users.FindByNameAsync(request.UserName.Trim());

        // Demo accounts sign in only through the demo button; deactivated ones not at all.
        if (user is null || !user.IsActive || user.IsDemo)
        {
            // Check a password anyway, so an unknown username takes as long to refuse as a wrong password.
            Hasher.VerifyHashedPassword(NoOne, NoOnesHash.Value, request.Password);
            if (user is not null)
            {
                db.Record(user.Id, AuditAction.SignInFailed, now, user.UserName, user.IsActive ? "Demo account" : "Deactivated account");
                await db.SaveChangesAsync();
            }

            return Refused();
        }

        var result = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (!result.Succeeded)
        {
            db.Record(user.Id, AuditAction.SignInFailed, now, user.UserName, result.IsLockedOut ? "Locked out after repeated failures" : "Wrong password");
            await db.SaveChangesAsync();
            return Refused();
        }

        return TypedResults.Ok(await CompleteSignInAsync(user, signIn, db, options.Value, now, null));
    }

    private static async Task<Results<Ok<MeDto>, NotFound>> DemoSignInAsync(
        DemoSignInRequest request, IOptions<AuthOptions> options, SignInManager<User> signIn, MillDbContext db, TimeProvider time)
    {
        if (!options.Value.Demo)
        {
            return TypedResults.NotFound();
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.IsDemo && u.IsActive && u.Role == request.Role);
        if (user is null)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(await CompleteSignInAsync(user, signIn, db, options.Value, time.GetUtcNow(), "Demo account"));
    }

    private static async Task<MeDto> CompleteSignInAsync(
        User user, SignInManager<User> signIn, MillDbContext db, AuthOptions options, DateTimeOffset now, string? details)
    {
        // A session cookie: closing the browser ends it, and it lasts at most 12 hours (a shift and some overlap).
        await signIn.SignInAsync(user, isPersistent: false);
        user.LastSignInAt = now.ToUniversalTime();
        db.Record(user.Id, AuditAction.SignedIn, now, user.UserName, details);
        await db.SaveChangesAsync();
        return Me(await signIn.CreateUserPrincipalAsync(user), options);
    }

    private static async Task<NoContent> SignOutAsync(ClaimsPrincipal user, SignInManager<User> signIn, MillDbContext db, TimeProvider time)
    {
        if (user.UserId() is { } id)
        {
            db.Record(id, AuditAction.SignedOut, time.GetUtcNow(), user.Identity?.Name);
            await db.SaveChangesAsync();
        }

        await signIn.SignOutAsync();
        return TypedResults.NoContent();
    }

    private static ProblemHttpResult Refused() => TypedResults.Problem(
        statusCode: StatusCodes.Status401Unauthorized, title: "Not signed in", detail: WrongCredentials);
}
