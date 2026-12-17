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
                    return [ended];
                }

                track.OpenCode = reading.StopCode;
                return [ended, Started(reading)];
            }

            if (!stopped)
            {
                return [];
            }

            track.OpenCode = reading.StopCode;
            return [Started(reading)];
        }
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
    }
}
