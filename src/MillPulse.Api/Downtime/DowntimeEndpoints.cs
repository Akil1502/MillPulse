using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MillPulse.Api.Data;
using MillPulse.Api.Reporting;
using MillPulse.Api.Users;
using MillPulse.Core.Downtime;
using MillPulse.Core.Floor;
using MillPulse.Core.Shifts;
using MillPulse.Core.Users;

namespace MillPulse.Api.Downtime;

public sealed record DowntimeEventDto(
    long Id,
    int MachineId,
    string MachineCode,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    double DurationSeconds,
    MachineState State,
    StopCode ReportedCode,
    StopCode? ConfirmedCode,
    StopCode Reason,
    bool NeedsReason,
    string? ConfirmedBy);

public sealed record SectionDowntimeDto(string SectionCode, string SectionName, IReadOnlyList<DowntimeEventDto> Events);

public sealed record ConfirmReasonRequest([property: Required] StopCode? Code);

public static class DowntimeEndpoints
{
    public const string RateLimitPolicy = "operator";
    private const int MaxEvents = 200;

    public static IEndpointRouteBuilder MapDowntimeEndpoints(this IEndpointRouteBuilder app)
    {
        var downtime = app.MapGroup("/api/downtime").WithTags("Downtime");

        downtime.MapGet("/", SectionStops)
            .WithSummary("Recent stops in a section, newest first, with whether each still needs a reason.");
        downtime.MapPut("/{id:long}/reason", ConfirmReason)
            .WithSummary("Confirms or corrects the reason for a stop.")
            .RequireAuthorization(nameof(Permission.ConfirmStops))
            .RequireRateLimiting(RateLimitPolicy);

        return app;
    }

    private static async Task<Results<Ok<SectionDowntimeDto>, NotFound<ProblemDetails>>> SectionStops(
        string section, MillDbContext db, TimeProvider time, IOptions<DowntimeOptions> options,
        CancellationToken cancellationToken, int hours = 8)
    {
        var found = await db.Sections.AsNoTracking()
            .Where(s => s.Code == section)
            .Select(s => new { s.Id, s.Code, s.Name })
            .SingleOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return TypedResults.NotFound(new ProblemDetails
            {
                Title = "Unknown section",
                Detail = $"There is no section with the code '{section}'.",
                Status = StatusCodes.Status404NotFound,
            });
        }

        var now = time.GetUtcNow();
        var since = (now - TimeSpan.FromHours(Math.Clamp(hours, 1, 24))).ToUniversalTime();
        var events = await db.DowntimeEvents.AsNoTracking()
            .Where(e => e.Machine.SectionId == found.Id && (e.StartedAt >= since || e.EndedAt == null))
            .OrderByDescending(e => e.StartedAt)
            .Take(MaxEvents)
            .Select(e => new { Event = e, e.Machine.Code, ConfirmedBy = e.ConfirmedBy == null ? null : e.ConfirmedBy.DisplayName })
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(new SectionDowntimeDto(
            found.Code, found.Name, events.Select(e => ToDto(e.Event, e.Code, e.ConfirmedBy, now, options.Value)).ToList()));
    }

    private static async Task<Results<Ok<DowntimeEventDto>, NotFound<ProblemDetails>, ValidationProblem>> ConfirmReason(
        long id, ConfirmReasonRequest request, ClaimsPrincipal by, MillDbContext db, TimeProvider time, ShiftCalendar shifts,
        IOptions<DowntimeOptions> options, CancellationToken cancellationToken)
    {
        if (request.Code is not { } code || !ReasonPolicy.IsSelectable(code))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["code"] = ["Choose one of the stop reasons."],
            });
        }

        var stop = await db.DowntimeEvents.Include(e => e.Machine).SingleOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (stop is null)
        {
            return TypedResults.NotFound(new ProblemDetails
            {
                Title = "Unknown stop",
                Detail = "This stop no longer exists.",
                Status = StatusCodes.Status404NotFound,
            });
        }

        var now = time.GetUtcNow();
        stop.ConfirmedCode = code;
        stop.ConfirmedAt = now.ToUniversalTime();
        stop.ConfirmedById = by.UserId();
        var startedLocal = TimeZoneInfo.ConvertTime(stop.StartedAt, shifts.TimeZone);
        db.Record(by, AuditAction.StopReasonConfirmed, now, stop.Machine.Code,
            string.Create(CultureInfo.InvariantCulture,
                $"{ShiftReportWorkbook.ReasonLabel(code)} (machine reported {ShiftReportWorkbook.ReasonLabel(stop.ReportedCode)}), for the stop from {startedLocal:dd MMM HH:mm}"));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ToDto(stop, stop.Machine.Code, by.DisplayName(), now, options.Value));
    }

    private static DowntimeEventDto ToDto(DowntimeEvent e, string machineCode, string? confirmedBy, DateTimeOffset now, DowntimeOptions options)
    {
        var duration = (e.EndedAt ?? now) - e.StartedAt;
        return new DowntimeEventDto(
            e.Id, e.MachineId, machineCode, e.StartedAt, e.EndedAt, Math.Round(Math.Max(0, duration.TotalSeconds)),
            e.State, e.ReportedCode, e.ConfirmedCode, e.Reason,
            ReasonPolicy.NeedsReason(e.State, e.ReportedCode, e.ConfirmedCode, duration, options.ReasonRequiredAfter),
            confirmedBy);
    }
}
