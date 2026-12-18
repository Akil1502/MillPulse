using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MillPulse.Api.Data;
using MillPulse.Api.Scaling;
using MillPulse.Api.Users;
using MillPulse.Core.Alerts;
using MillPulse.Core.Live;

namespace MillPulse.Api.Maintenance;

public sealed class AlertOptions
{
    public const string Section = "Alerts";

    public bool Enabled { get; init; } = true;

    /// <summary>How often the rules are evaluated.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>An open alert nobody has acknowledged for this long is escalated automatically.</summary>
    public TimeSpan AutoEscalateAfter { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// After a restart or a change of leader the rules have no history yet, so for this long alerts are raised but
    /// not resolved: an alert left open before is not closed just because its condition has not been seen again yet.
    /// </summary>
    public TimeSpan WarmUp { get; init; } = TimeSpan.FromSeconds(90);
}

public sealed record AlertChanges(int Raised, int Updated, int Resolved, int Escalated)
{
    public bool Any => Raised + Updated + Resolved + Escalated > 0;
}

/// <summary>
/// Evaluates the alert rules against the live floor every few seconds and keeps the alerts table in step: a new
/// condition raises an alert, a continuing one updates it, a cleared one resolves it, and an alert nobody has
/// acknowledged in time is escalated. Every change is pushed to the browsers.
/// </summary>
public sealed partial class AlertService(
    AlertEngine engine,
    LiveFloorState floor,
    AlertFeed feed,
    Leadership leadership,
    IServiceScopeFactory scopes,
    TimeProvider time,
    IOptions<AlertOptions> options,
    ILogger<AlertService> logger) : BackgroundService
{
    private Dictionary<string, int>? _sectionIds;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using (var scope = scopes.CreateAsyncScope())
        {
            await feed.RefreshLocalAsync(scope.ServiceProvider.GetRequiredService<MillDbContext>(), stoppingToken);
        }

        using var timer = new PeriodicTimer(options.Value.Interval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            // Every instance observes the floor, but only the leader raises and resolves alerts.
            if (!leadership.IsLeader || leadership.Since is not { } leaderSince)
            {
                continue;
            }

            try
            {
                var now = time.GetUtcNow();
                var conditions = engine.Evaluate(floor.Snapshot(), now);
                var changes = await ApplyAsync(conditions, now, canResolve: now - leaderSince >= options.Value.WarmUp, stoppingToken);
                if (changes.Raised + changes.Resolved + changes.Escalated > 0)
                {
                    LogChanges(changes.Raised, changes.Resolved, changes.Escalated);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(ex);
            }
        }
    }

    /// <summary>Brings the open alerts in line with the conditions that hold at <paramref name="now"/>.</summary>
    internal async Task<AlertChanges> ApplyAsync(
        IReadOnlyList<AlertCondition> conditions, DateTimeOffset now, bool canResolve, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MillDbContext>();
        _sectionIds ??= await db.Sections.AsNoTracking().ToDictionaryAsync(s => s.Code, s => s.Id, cancellationToken);
        var utc = now.ToUniversalTime();

        var open = await db.Alerts.Include(a => a.Machine).Include(a => a.Section)
            .Where(a => a.ResolvedAt == null).ToListAsync(cancellationToken);
        var unmatched = open.ToDictionary(a => (a.Rule, a.SubjectKey));
        int raised = 0, updated = 0, resolved = 0, escalated = 0;

        foreach (var condition in conditions)
        {
            if (unmatched.Remove((condition.Rule, condition.SubjectKey), out var alert))
            {
                if (alert.Message != condition.Message || alert.Severity < condition.Severity)
                {
                    alert.Message = condition.Message;
                    alert.Value = condition.Value;
                    alert.Limit = condition.Limit;
                    alert.Severity = condition.Severity > alert.Severity ? condition.Severity : alert.Severity;
                    alert.UpdatedAt = utc;
                    updated++;
                }
            }
            else if (_sectionIds.TryGetValue(condition.SectionCode, out var sectionId))
            {
                db.Alerts.Add(new Alert
                {
                    Rule = condition.Rule,
                    Severity = condition.Severity,
                    SubjectKey = condition.SubjectKey,
                    SectionId = sectionId,
                    MachineId = condition.MachineId,
                    Message = condition.Message,
                    Value = condition.Value,
                    Limit = condition.Limit,
                    RaisedAt = utc,
                    UpdatedAt = utc,
                });
                raised++;
            }
        }

        if (canResolve)
        {
            foreach (var alert in unmatched.Values)
            {
                alert.ResolvedAt = utc;
                alert.UpdatedAt = utc;
                resolved++;
            }
        }

        foreach (var alert in open.Where(a => a.ResolvedAt is null
            && a.AcknowledgedAt is null
            && a.EscalatedAt is null
            && now - a.RaisedAt >= options.Value.AutoEscalateAfter))
        {
            alert.EscalatedAt = utc;
            alert.AutoEscalated = true;
            alert.UpdatedAt = utc;
            db.Record((int?)null, AuditAction.AlertAutoEscalated, now, alert.Machine?.Code ?? alert.Section.Name, alert.Message);
            escalated++;
        }

        var changes = new AlertChanges(raised, updated, resolved, escalated);
        if (changes.Any)
        {
            await db.SaveChangesAsync(cancellationToken);
            await feed.RefreshAsync(db, cancellationToken);
        }

        return changes;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Alerts: {Raised} raised, {Resolved} resolved, {Escalated} escalated")]
    private partial void LogChanges(int raised, int resolved, int escalated);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Evaluating alerts failed; trying again on the next tick")]
    private partial void LogFailed(Exception exception);
}
