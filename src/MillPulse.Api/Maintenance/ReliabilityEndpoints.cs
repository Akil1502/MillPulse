using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using MillPulse.Api.Data;
using MillPulse.Core.Floor;
using MillPulse.Core.Maintenance;

namespace MillPulse.Api.Maintenance;

public static class ReliabilityEndpoints
{
    public static IEndpointRouteBuilder MapReliabilityEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/maintenance/reliability", GetAsync)
            .WithTags("Maintenance")
            .WithSummary("MTBF and MTTR per machine over the last days, least reliable first, with plant totals.");
        return app;
    }

    private static async Task<Ok<ReliabilityReportDto>> GetAsync(
        MillDbContext db, TimeProvider time, CancellationToken cancellationToken, int days = 7)
    {
        days = Math.Clamp(days, 1, 30);
        var now = time.GetUtcNow();
        var from = (now - TimeSpan.FromDays(days)).ToUniversalTime();

        var machines = await db.Machines.AsNoTracking()
            .OrderBy(m => m.Section.DisplayOrder).ThenBy(m => m.Position)
            .Select(m => new { m.Id, m.Code, SectionCode = m.Section.Code })
            .ToListAsync(cancellationToken);

        // Running time from the shift rollups: shifts that started in the period.
        var runSeconds = await db.MachineShifts.AsNoTracking()
            .Where(s => s.ShiftStart >= from)
            .GroupBy(s => s.MachineId)
            .Select(g => new { MachineId = g.Key, Seconds = g.Sum(s => (long)s.RunSeconds) })
            .ToDictionaryAsync(x => x.MachineId, x => x.Seconds, cancellationToken);

        // Failures: breakdowns whose reason (as confirmed by an operator, else as reported) is a fault.
        var failures = await db.DowntimeEvents.AsNoTracking()
            .Where(e => e.StartedAt >= from && e.State == MachineState.Stopped
                && (e.ConfirmedCode == StopCode.Mechanical || e.ConfirmedCode == StopCode.Electrical
                    || (e.ConfirmedCode == null && (e.ReportedCode == StopCode.Mechanical || e.ReportedCode == StopCode.Electrical))))
            .Select(e => new { e.MachineId, e.StartedAt, e.EndedAt })
            .ToListAsync(cancellationToken);
        var failuresByMachine = failures.ToLookup(f => f.MachineId);

        var openTotal = await db.WorkOrders.CountAsync(w => w.Status != WorkOrderStatus.Done, cancellationToken);
        var openOrders = await db.WorkOrders.AsNoTracking()
            .Where(w => w.Status != WorkOrderStatus.Done && w.MachineId != null)
            .GroupBy(w => w.MachineId!.Value)
            .Select(g => new { MachineId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.MachineId, x => x.Count, cancellationToken);

        var alerts = await db.Alerts.AsNoTracking()
            .Where(a => a.RaisedAt >= from)
            .Select(a => new { a.RaisedAt, a.AcknowledgedAt })
            .ToListAsync(cancellationToken);
        var acknowledged = alerts.Where(a => a.AcknowledgedAt is not null).ToList();

        var rows = machines
            .Select(m =>
            {
                var own = failuresByMachine[m.Id].ToList();
                var repairs = own.Where(f => f.EndedAt is not null).Select(f => f.EndedAt!.Value - f.StartedAt).ToList();
                var figures = Reliability.Compute(runSeconds.GetValueOrDefault(m.Id), own.Count, repairs);
                return new MachineReliabilityDto(
                    m.Id, m.Code, m.SectionCode, figures.Failures, Math.Round(figures.RunHours, 2),
                    Math.Round(figures.RepairHours, 2), Round(figures.MtbfHours, 2), Round(figures.MttrMinutes, 1),
                    openOrders.GetValueOrDefault(m.Id));
            })
            .Where(m => m.RunHours > 0 || m.Failures > 0)
            .OrderBy(m => m.MtbfHours ?? double.MaxValue)
            .ThenByDescending(m => m.Failures)
            .ThenBy(m => m.Code)
            .ToList();

        var allRepairs = failures.Where(f => f.EndedAt is not null).Select(f => f.EndedAt!.Value - f.StartedAt).ToList();
        var plant = Reliability.Compute(runSeconds.Values.Sum(), failures.Count, allRepairs);

        return TypedResults.Ok(new ReliabilityReportDto(
            days,
            from,
            plant.Failures,
            Math.Round(plant.RunHours, 1),
            Round(plant.MtbfHours, 2),
            Round(plant.MttrMinutes, 1),
            alerts.Count,
            acknowledged.Count > 0
                ? Math.Round(acknowledged.Average(a => (a.AcknowledgedAt!.Value - a.RaisedAt).TotalMinutes), 1)
                : null,
            openTotal,
            rows));
    }

    private static double? Round(double? value, int digits) => value is { } v ? Math.Round(v, digits) : null;
}
