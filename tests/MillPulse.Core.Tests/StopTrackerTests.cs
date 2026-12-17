using MillPulse.Core.Downtime;
using MillPulse.Core.Floor;
using MillPulse.Core.Telemetry;

namespace MillPulse.Core.Tests;

public sealed class StopTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);
    private readonly StopTracker _tracker = new();

    private IReadOnlyList<StopTransition> Observe(int second, StopCode code = StopCode.None, int machineId = 1) =>
        _tracker.Observe(new TelemetryMessage(
            machineId, T0.AddSeconds(second), StopCodes.StateFor(code), code, 0, 0, 0, 40, 55));

    [Fact]
    public void Running_machines_produce_no_events()
    {
        Assert.Empty(Observe(0));
        Assert.Empty(Observe(1));
    }

    [Fact]
    public void A_stop_starts_at_its_first_reading_and_ends_when_the_machine_runs_again()
    {
        Observe(0);

        var started = Assert.Single(Observe(1, StopCode.Mechanical));
        Assert.Empty(Observe(2, StopCode.Mechanical));
        var ended = Assert.Single(Observe(3));

        Assert.Equal(new StopTransition(StopTransitionKind.Started, 1, T0.AddSeconds(1), MachineState.Stopped, StopCode.Mechanical), started);
        Assert.Equal(new StopTransition(StopTransitionKind.Ended, 1, T0.AddSeconds(3)), ended);
    }

    [Fact]
    public void A_change_of_reason_ends_one_stop_and_starts_another()
    {
        Observe(0, StopCode.Doffing);

        var transitions = Observe(1, StopCode.Mechanical);

        Assert.Equal([StopTransitionKind.Ended, StopTransitionKind.Started], transitions.Select(t => t.Kind));
        Assert.Equal(MachineState.Stopped, transitions[1].State);
    }

    [Fact]
    public void Machines_are_tracked_separately()
    {
        Observe(0, StopCode.Electrical, machineId: 1);

        Assert.Empty(Observe(1, machineId: 2));
        Assert.Single(Observe(1, machineId: 1));
    }

    [Fact]
    public void Late_readings_are_ignored()
    {
        Observe(5, StopCode.Mechanical);

        Assert.Empty(Observe(4));
    }

    [Fact]
    public void A_machine_that_goes_quiet_has_its_stop_closed_at_its_last_reading()
    {
        Observe(0, StopCode.PowerFailure);
        Observe(1, StopCode.PowerFailure);

        Assert.Empty(_tracker.CloseStale(T0.AddSeconds(5), TimeSpan.FromSeconds(10)));
        var closed = Assert.Single(_tracker.CloseStale(T0.AddSeconds(20), TimeSpan.FromSeconds(10)));

        Assert.Equal(T0.AddSeconds(1), closed.At);
        Assert.Empty(_tracker.CloseStale(T0.AddSeconds(30), TimeSpan.FromSeconds(10)));
    }
}
