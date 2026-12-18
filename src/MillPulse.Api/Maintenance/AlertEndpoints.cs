using MillPulse.Core.Users;
using MillPulse.Api.Users;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MillPulse.Api.Data;
using MillPulse.Api.Downtime;
using MillPulse.Core.Alerts;

namespace MillPulse.Api.Maintenance;

public static class AlertEndpoints
{
    private const int MaxHistory = 200;

    public static IEndpointRouteBuilder MapAlertEndpoints(this IEndpointRouteBuilder app)
    {
        var alerts = app.MapGroup("/api/alerts").WithTags("Alerts");

        alerts.MapGet("/", ListAsync)
            .WithSummary("Open alerts, or with open=false every alert raised in the last hours, newest first.");
        alerts.MapPost("/{id:long}/acknowledge", AcknowledgeAsync)
            .RequireAuthorization(nameof(Permission.HandleAlerts))
            .WithSummary("Marks an alert as seen: someone is looking into it. Stops it escalating by itself.")
            .RequireRateLimiting(DowntimeEndpoints.RateLimitPolicy);
        alerts.MapPost("/{id:long}/escalate", EscalateAsync)
            .RequireAuthorization(nameof(Permission.HandleAlerts))
            .WithSummary("Hands an alert to the shift supervisor.")
            .RequireRateLimiting(DowntimeEndpoints.RateLimitPolicy);
        alerts.MapPost("/{id:long}/work-order", CreateWorkOrderAsync)
            .RequireAuthorization(nameof(Permission.HandleAlerts))
            .WithSummary("Raises a maintenance work order from an alert.")
            .RequireRateLimiting(DowntimeEndpoints.RateLimitPolicy);

        return app;
    }

    private static async Task<Ok<List<AlertDto>>> ListAsync(
        MillDbContext db, TimeProvider time, CancellationToken cancellationToken, bool open = true, int hours = 24)
    {
        var query = db.Alerts.AsNoTracking();
        if (open)
        {
            query = query.Where(a => a.ResolvedAt == null);
        }
        else
        {
            var since = (time.GetUtcNow() - TimeSpan.FromHours(Math.Clamp(hours, 1, 168))).ToUniversalTime();
            query = query.Where(a => a.RaisedAt >= since || a.ResolvedAt == null);
        }

        return TypedResults.Ok(await query.OrderByDescending(a => a.RaisedAt).Take(MaxHistory).ToDtos().ToListAsync(cancellationToken));
    }

    private static Task<Results<Ok<AlertDto>, NotFound<ProblemDetails>, Conflict<ProblemDetails>>> AcknowledgeAsync(
        long id, ClaimsPrincipal by, MillDbContext db, AlertFeed feed, TimeProvider time, CancellationToken cancellationToken) =>
        UpdateOpenAsync(id, db, feed, cancellationToken, alert =>
        {
            if (alert.AcknowledgedAt is null)
            {
                var now = time.GetUtcNow();
                alert.AcknowledgedAt = now.ToUniversalTime();
                alert.AcknowledgedById = by.UserId();
                db.Record(by, AuditAction.AlertAcknowledged, now, Subject(alert), alert.Message);
            }
        });

    private static Task<Results<Ok<AlertDto>, NotFound<ProblemDetails>, Conflict<ProblemDetails>>> EscalateAsync(
        long id, ClaimsPrincipal by, MillDbContext db, AlertFeed feed, TimeProvider time, CancellationToken cancellationToken) =>
        UpdateOpenAsync(id, db, feed, cancellationToken, alert =>
        {
            if (alert.EscalatedAt is null)
            {
                var now = time.GetUtcNow();
                alert.EscalatedAt = now.ToUniversalTime();
                alert.EscalatedById = by.UserId();
                db.Record(by, AuditAction.AlertEscalated, now, Subject(alert), alert.Message);
            }
        });

    /// <summary>"RA-07", or the section's name for a section alert, for the audit trail.</summary>
    private static string Subject(Alert alert) => alert.Machine?.Code ?? alert.Section.Name;

    private static async Task<Results<Ok<AlertDto>, NotFound<ProblemDetails>, Conflict<ProblemDetails>>> UpdateOpenAsync(
        long id, MillDbContext db, AlertFeed feed, CancellationToken cancellationToken, Action<Alert> change)
    {
        var alert = await db.Alerts.Include(a => a.Machine).Include(a => a.Section).SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (alert is null)
        {
            return TypedResults.NotFound(UnknownAlert());
        }

        if (alert.ResolvedAt is not null)
        {
            return TypedResults.Conflict(new ProblemDetails
            {
                Title = "Alert already resolved",
                Detail = "This alert's condition has cleared, so there is nothing left to act on.",
                Status = StatusCodes.Status409Conflict,
            });
        }

        change(alert);
        await db.SaveChangesAsync(cancellationToken);
        await feed.RefreshAsync(db, cancellationToken);
        return TypedResults.Ok(await db.Alerts.AsNoTracking().Where(a => a.Id == id).ToDtos().SingleAsync(cancellationToken));
    }

    private static async Task<Results<Created<WorkOrderDto>, NotFound<ProblemDetails>, Conflict<ProblemDetails>>> CreateWorkOrderAsync(
        long id, ClaimsPrincipal by, MillDbContext db, AlertFeed feed, TimeProvider time, CancellationToken cancellationToken)
    {
        var alert = await db.Alerts
            .Include(a => a.Section)
            .Include(a => a.Machine)
            .Include(a => a.WorkOrder)
            .SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (alert is null)
        {
            return TypedResults.NotFound(UnknownAlert());
        }

        if (alert.WorkOrder is { } existing)
        {
            return TypedResults.Conflict(new ProblemDetails
            {
                Title = "Work order already raised",
                Detail = $"Work order {existing.Id} already covers this alert.",
                Status = StatusCodes.Status409Conflict,
            });
        }

        var now = time.GetUtcNow().ToUniversalTime();
        var order = new WorkOrder
        {
            SectionId = alert.SectionId,
            MachineId = alert.MachineId,
            AlertId = alert.Id,
            Title = TitleFor(alert),
            Description = alert.Message,
            Priority = alert.Severity == AlertSeverity.Critical || alert.EscalatedAt is not null
                ? WorkOrderPriority.Urgent
                : WorkOrderPriority.Normal,
            Status = WorkOrderStatus.Open,
            CreatedAt = now,
            CreatedById = by.UserId(),
        };
        db.WorkOrders.Add(order);
        // Raising a work order means someone has taken the alert on.
        if (alert.AcknowledgedAt is null)
        {
            alert.AcknowledgedAt = now;
            alert.AcknowledgedById = by.UserId();
        }

        db.Record(by, AuditAction.WorkOrderCreated, now, Subject(alert), $"{order.Title} ({order.Priority}), from an alert");
        await db.SaveChangesAsync(cancellationToken);
        await feed.RefreshAsync(db, cancellationToken);

        var dto = await db.WorkOrders.AsNoTracking().Where(w => w.Id == order.Id).ToDtos().SingleAsync(cancellationToken);
        return TypedResults.Created($"/api/work-orders/{order.Id}", dto);
    }

    internal static string TitleFor(Alert alert)
    {
        var subject = alert.Machine?.Code ?? alert.Section.Name;
        return alert.Rule switch
        {
            AlertRule.MotorTemperature => $"{subject}: motor running hot",
            AlertRule.RepeatedStops => $"{subject}: keeps breaking down",
            AlertRule.Humidity => $"{subject}: humidity out of range",
            AlertRule.EndBreaks => $"{subject}: too many end breaks",
            _ => $"{subject}: check equipment",
        };
    }

    private static ProblemDetails UnknownAlert() => new()
    {
        Title = "Unknown alert",
        Detail = "There is no alert with this id.",
        Status = StatusCodes.Status404NotFound,
    };
}
