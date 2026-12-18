using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MillPulse.Api.Data;
using MillPulse.Api.Downtime;
using MillPulse.Core.Users;

namespace MillPulse.Api.Users;

public sealed record UserDto(
    int Id, string UserName, string DisplayName, Role Role, bool IsActive, bool IsDemo,
    DateTimeOffset CreatedAt, DateTimeOffset? LastSignInAt);

/// <param name="UserName">Lowercase letters, digits, dots, dashes and underscores.</param>
/// <param name="Password">At least 10 characters. Length matters more than symbols.</param>
public sealed record CreateUserRequest(
    [Required, StringLength(40, MinimumLength = 3), RegularExpression("^[a-z0-9._-]+$")] string UserName,
    [Required, StringLength(80, MinimumLength = 2)] string DisplayName,
    Role Role,
    [Required, StringLength(200)] string Password);

public sealed record ChangeRoleRequest(Role Role);

/// <summary>Managers create accounts, change roles and deactivate people who have left. Users are never deleted.</summary>
public static class UserEndpoints
{
    public static IEndpointRouteBuilder MapUserEndpoints(this IEndpointRouteBuilder app)
    {
        var users = app.MapGroup("/api/users").WithTags("Users")
            .RequireAuthorization(nameof(Permission.ManageUsers))
            .RequireRateLimiting(DowntimeEndpoints.RateLimitPolicy);

        users.MapGet("/", ListAsync).WithSummary("Every account, by role.");

        // On the public demo anyone can be the demo manager, so a demo session there may look but not change.
        var changes = users.MapGroup("").AddEndpointFilter(NotOnPublicDemoAsync);
        changes.MapPost("/", CreateAsync).WithSummary("Creates an account.");
        changes.MapPut("/{id:int}/role", ChangeRoleAsync).WithSummary("Changes someone's role; their session ends.");
        changes.MapPost("/{id:int}/deactivate", DeactivateAsync).WithSummary("Stops someone signing in; their session ends within a minute.");
        changes.MapPost("/{id:int}/reactivate", ReactivateAsync).WithSummary("Lets a deactivated account sign in again.");

        return app;
    }

    private static async ValueTask<object?> NotOnPublicDemoAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var options = context.HttpContext.RequestServices.GetRequiredService<IOptions<AuthOptions>>().Value;
        if (context.HttpContext.User.IsPublicDemo(options))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Not on the public demo",
                detail: "Anyone can use the demo accounts, so on the public demo they can look at accounts but not change them.");
        }

        return await next(context);
    }

    private static async Task<Ok<List<UserDto>>> ListAsync(MillDbContext db, CancellationToken cancellationToken) =>
        TypedResults.Ok(await db.Users.AsNoTracking()
            .OrderByDescending(u => u.IsActive).ThenBy(u => u.Role).ThenBy(u => u.DisplayName)
            .Select(u => new UserDto(u.Id, u.UserName!, u.DisplayName, u.Role, u.IsActive, u.IsDemo, u.CreatedAt, u.LastSignInAt))
            .ToListAsync(cancellationToken));

    private static async Task<Results<Created<UserDto>, ValidationProblem>> CreateAsync(
        CreateUserRequest request, ClaimsPrincipal by, UserManager<User> users, MillDbContext db, TimeProvider time)
    {
        if (!Enum.IsDefined(request.Role))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["role"] = ["Choose a role."] });
        }

        var now = time.GetUtcNow();
        var user = new User
        {
            UserName = request.UserName,
            DisplayName = request.DisplayName.Trim(),
            Role = request.Role,
            CreatedAt = now.ToUniversalTime(),
            LockoutEnabled = true,
        };
        db.Record(by, AuditAction.UserCreated, now, user.UserName, $"{user.DisplayName}, {user.Role}");
        var result = await users.CreateAsync(user, request.Password);
        if (!result.Succeeded)
        {
            db.ChangeTracker.Clear();
            return TypedResults.ValidationProblem(Errors(result));
        }

        return TypedResults.Created($"/api/users/{user.Id}", ToDto(user));
    }

    private static Task<Results<Ok<UserDto>, NotFound<ProblemDetails>, Conflict<ProblemDetails>, ValidationProblem>> ChangeRoleAsync(
        int id, ChangeRoleRequest request, ClaimsPrincipal by, UserManager<User> users, MillDbContext db, TimeProvider time)
    {
        if (!Enum.IsDefined(request.Role))
        {
            return Task.FromResult<Results<Ok<UserDto>, NotFound<ProblemDetails>, Conflict<ProblemDetails>, ValidationProblem>>(
                TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["role"] = ["Choose a role."] }));
        }

        return ChangeAsync(id, by, users, db, time, user =>
        {
            var from = user.Role;
            user.Role = request.Role;
            return (AuditAction.UserRoleChanged, $"{from} to {request.Role}");
        });
    }

    private static Task<Results<Ok<UserDto>, NotFound<ProblemDetails>, Conflict<ProblemDetails>, ValidationProblem>> DeactivateAsync(
        int id, ClaimsPrincipal by, UserManager<User> users, MillDbContext db, TimeProvider time) =>
        ChangeAsync(id, by, users, db, time, user =>
        {
            user.IsActive = false;
            return (AuditAction.UserDeactivated, null);
        });

    private static Task<Results<Ok<UserDto>, NotFound<ProblemDetails>, Conflict<ProblemDetails>, ValidationProblem>> ReactivateAsync(
        int id, ClaimsPrincipal by, UserManager<User> users, MillDbContext db, TimeProvider time) =>
        ChangeAsync(id, by, users, db, time, user =>
        {
            user.IsActive = true;
            return (AuditAction.UserReactivated, null);
        });

    private static async Task<Results<Ok<UserDto>, NotFound<ProblemDetails>, Conflict<ProblemDetails>, ValidationProblem>> ChangeAsync(
        int id, ClaimsPrincipal by, UserManager<User> users, MillDbContext db, TimeProvider time,
        Func<User, (AuditAction Action, string? Details)> change)
    {
        var user = await users.FindByIdAsync(id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (user is null)
        {
            return TypedResults.NotFound(new ProblemDetails
            {
                Title = "Unknown user", Detail = "There is no account with this id.", Status = StatusCodes.Status404NotFound,
            });
        }

        if (user.IsDemo || user.Id == by.UserId())
        {
            return TypedResults.Conflict(new ProblemDetails
            {
                Title = "Account cannot be changed",
                Detail = user.IsDemo
                    ? "Demo accounts are shared by everyone trying the demo, so they cannot be changed."
                    : "You cannot change your own role or deactivate yourself; ask another manager.",
                Status = StatusCodes.Status409Conflict,
            });
        }

        var (action, details) = change(user);
        db.Record(by, action, time.GetUtcNow(), user.UserName, details);
        // A new security stamp ends the user's sessions: the cookie is checked against it every minute.
        await users.UpdateSecurityStampAsync(user);
        return TypedResults.Ok(ToDto(user));
    }

    private static UserDto ToDto(User u) =>
        new(u.Id, u.UserName!, u.DisplayName, u.Role, u.IsActive, u.IsDemo, u.CreatedAt, u.LastSignInAt);

    private static Dictionary<string, string[]> Errors(IdentityResult result) => result.Errors
        .GroupBy(e => e.Code switch
        {
            var c when c.StartsWith("Password", StringComparison.Ordinal) => "password",
            "DuplicateUserName" or "InvalidUserName" => "userName",
            _ => "",
        })
        .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray());
}
