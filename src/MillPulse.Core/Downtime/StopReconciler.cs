namespace MillPulse.Core.Downtime;

/// <summary>A machine as the stop tracker sees it: its open stop (if any) and since when it has been running.</summary>
public sealed record TrackedMachine(
    int MachineId,
    DateTimeOffset LastReadingAt,
    Floor.StopCode? OpenCode,
    Floor.MachineState OpenState,
    DateTimeOffset? OpenSince,
    DateTimeOffset? RunningSince);

/// <summary>A stop the database still has open.</summary>
public sealed record OpenStopEvent(long Id, int MachineId, DateTimeOffset StartedAt, Floor.StopCode ReportedCode);

/// <param name="Close">Open events to end, and when.</param>
/// <param name="CloseAtLastReading">Open events of machines this instance has not heard from: end them at the machine's last stored reading.</param>
/// <param name="Start">Stops this instance sees that the database does not have open.</param>
public sealed record ReconcilePlan(
    IReadOnlyList<(long EventId, DateTimeOffset At)> Close,
    IReadOnlyList<long> CloseAtLastReading,
    IReadOnlyList<StopTransition> Start)
{
    public bool IsEmpty => Close.Count == 0 && CloseAtLastReading.Count == 0 && Start.Count == 0;
}

/// <summary>
/// Brings the stored open stops in line with what an instance's own stop tracker sees, when that instance becomes
/// the leader: after a restart, or when it takes over from a leader that stopped. Every instance tracks stops from
/// the telemetry it receives, but only the leader writes them, so the database may be behind (stops that ended
/// while no leader was writing) or missing a stop that began during the handover.
/// </summary>
public static class StopReconciler
{
    public static ReconcilePlan Plan(IReadOnlyList<OpenStopEvent> stored, IReadOnlyList<TrackedMachine> tracked)
    {
        var open = stored.ToDictionary(e => e.MachineId);
        var close = new List<(long, DateTimeOffset)>();
        var start = new List<StopTransition>();

        foreach (var machine in tracked)
        {
            open.Remove(machine.MachineId, out var existing);
            if (machine is { OpenCode: { } code, OpenSince: { } since })
            {
                if (existing is not null && existing.ReportedCode == code)
                {
                    continue; // Same stop; the stored start is the more accurate one.
                }

                if (existing is not null)
                {
                    close.Add((existing.Id, Later(existing.StartedAt, since)));
                }

                start.Add(new StopTransition(StopTransitionKind.Started, machine.MachineId, since, machine.OpenState, code));
            }
            else if (existing is not null)
            {
                // Running again (or gone quiet): the stop ended when it was last seen stopped.
                close.Add((existing.Id, Later(existing.StartedAt, machine.RunningSince ?? machine.LastReadingAt)));
            }
        }

        return new ReconcilePlan(close, open.Values.Select(e => e.Id).ToList(), start);
    }

    private static DateTimeOffset Later(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}
