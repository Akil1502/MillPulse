using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using MillPulse.Api.Data;
using MillPulse.Core.Users;

namespace MillPulse.Api.Users;

/// <param name="By">Who did it; empty when the system acted by itself.</param>
public sealed record AuditEntryDto(long Id, DateTimeOffset At, int? UserId, string? By, AuditAction Action, string? Target, string? Details);

/// <param name="Before">Pass this as before= to get the next, older page; empty at the end.</param>
public sealed record AuditPageDto(IReadOnlyList<AuditEntryDto> Entries, long? Before);

public static class AuditEndpoints
{
    private const int PageSize = 100;

    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/audit", GetAsync)
            .WithTags("Audit")
            .RequireAuthorization(nameof(Permission.ViewAudit))
            .WithSummary("Who did what in the last days, newest first, a page at a time.");
        return app;
    }

    private static async Task<Ok<AuditPageDto>> GetAsync(
        MillDbContext db, TimeProvider time, CancellationToken cancellationToken,
        int days = 7, AuditAction? action = null, int? userId = null, long? before = null)
    {
        var since = (time.GetUtcNow() - TimeSpan.FromDays(Math.Clamp(days, 1, 90))).ToUniversalTime();
        var query = db.AuditEntries.AsNoTracking().Where(e => e.At >= since);
        if (action is { } a)
        {
            query = query.Where(e => e.Action == a);
        }

        if (userId is { } u)
        {
            query = query.Where(e => e.UserId == u);
        }

        if (before is { } b)
        {
            query = query.Where(e => e.Id < b);
        }

        var entries = await query
            .OrderByDescending(e => e.Id)
            .Take(PageSize + 1)
            .Select(e => new AuditEntryDto(e.Id, e.At, e.UserId, e.User == null ? null : e.User.DisplayName, e.Action, e.Target, e.Details))
            .ToListAsync(cancellationToken);
        var more = entries.Count > PageSize;
        if (more)
        {
            entries.RemoveAt(PageSize);
        }

        return TypedResults.Ok(new AuditPageDto(entries, more ? entries[^1].Id : null));
    }
}
