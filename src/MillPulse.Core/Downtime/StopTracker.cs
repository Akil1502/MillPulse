using MillPulse.Core.Floor;
using MillPulse.Core.Telemetry;

namespace MillPulse.Core.Downtime;

public enum StopTransitionKind
{
    Started = 1,
    Ended = 2,
}

/// <summary>A machine stopped (with the reason its controller gave) or started running again.</summary>
public sealed record StopTransition(
    StopTransitionKind Kind,
    int MachineId,
    DateTimeOffset At,
    MachineState State = MachineState.Running,
    StopCode Code = StopCode.None);

/// <summary>
/// Turns the stream of readings into stop events: a stop starts with the first reading that is not running and ends
/// with the first running reading after it. A change of reason during a stop (a doff that turns into a mechanical
/// fault) ends one stop and starts the next. A machine that stops reporting has its stop closed at its last reading,
/// since nothing is known after that.
/// <para>Thread-safe. Transitions are rare, so one lock is enough for about 200 readings a second.</para>
/// </summary>
public sealed class StopTracker
{
    private readonly Lock _gate = new();
    private readonly Dictionary<int, MachineTrack> _machines = [];

    /// <summary>Records a reading. Returns the transitions it caused: none, one, or an end and a start.</summary>
    public IReadOnlyList<StopTransition> Observe(TelemetryMessage reading)
    {
        lock (_gate)
        {
            if (!_machines.TryGetValue(reading.MachineId, out var track))
            {
                track = new MachineTrack();
                _machines[reading.MachineId] = track;
            }
            else if (reading.Timestamp <= track.LastReadingAt)
            {
                return []; // Late or duplicate reading.
            }

            track.LastReadingAt = reading.Timestamp;
            var stopped = reading.State is MachineState.Idle or MachineState.Stopped;
            if (!stopped && track.RunningSince is null)
            {
                track.RunningSince = reading.Timestamp;
            }

            if (track.OpenCode is { } open)
            {
                if (stopped && open == reading.StopCode)
                {
                    return [];
                }

                track.OpenCode = null;
                var ended = new StopTransition(StopTransitionKind.Ended, reading.MachineId, reading.Timestamp);
                if (!stopped)
                {
                    track.RunningSince = reading.Timestamp;
                    return [ended];
                }

                Open(track, reading);
                return [ended, Started(reading)];
            }

            if (!stopped)
            {
                return [];
            }

            Open(track, reading);
            return [Started(reading)];
        }
    }

    /// <summary>What the tracker believes about every machine it has heard from, for reconciling stored stops.</summary>
    public IReadOnlyList<TrackedMachine> Snapshot()
    {
        lock (_gate)
        {
            return _machines
                .Select(m => new TrackedMachine(
                    m.Key, m.Value.LastReadingAt, m.Value.OpenCode, m.Value.OpenState, m.Value.OpenSince, m.Value.RunningSince))
                .ToList();
        }
    }

    private static void Open(MachineTrack track, TelemetryMessage reading)
    {
        track.OpenCode = reading.StopCode;
        track.OpenState = reading.State;
        track.OpenSince = reading.Timestamp;
        track.RunningSince = null;
    }

    /// <summary>Closes the stops of machines that have not reported for <paramref name="staleAfter"/>.</summary>
    public IReadOnlyList<StopTransition> CloseStale(DateTimeOffset now, TimeSpan staleAfter)
    {
        lock (_gate)
        {
            List<StopTransition>? closed = null;
            foreach (var (machineId, track) in _machines)
            {
                if (track.OpenCode is not null && now - track.LastReadingAt > staleAfter)
                {
                    track.OpenCode = null;
                    track.OpenSince = null;
                    (closed ??= []).Add(new StopTransition(StopTransitionKind.Ended, machineId, track.LastReadingAt));
                }
            }

            return closed ?? (IReadOnlyList<StopTransition>)[];
        }
    }

    private static StopTransition Started(TelemetryMessage reading) =>
        new(StopTransitionKind.Started, reading.MachineId, reading.Timestamp, reading.State, reading.StopCode);

    private sealed class MachineTrack
    {
        public DateTimeOffset LastReadingAt;
        public StopCode? OpenCode;
        public MachineState OpenState;
        public DateTimeOffset? OpenSince;
        public DateTimeOffset? RunningSince;
    }
}
