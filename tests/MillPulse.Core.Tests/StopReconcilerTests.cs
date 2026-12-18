using MillPulse.Core.Downtime;
using MillPulse.Core.Floor;
using MillPulse.Core.Telemetry;

namespace MillPulse.Core.Tests;

public sealed class StopReconcilerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    private static TrackedMachine Running(int id, int sinceSecond) =>
        new(id, T0.AddSeconds(sinceSecond + 30), null, MachineState.Running, null, T0.AddSeconds(sinceSecond));

    private static TrackedMachine Stopped(int id, StopCode code, int sinceSecond) =>
        new(id, T0.AddSeconds(sinceSecond + 30), code, StopCodes.StateFor(code), T0.AddSeconds(sinceSecond), null);

    private static OpenStopEvent Open(long id, int machineId, StopCode code, int startSecond) =>
        new(id, machineId, T0.AddSeconds(startSecond), code);

    [Fact]
    public void A_stop_both_sides_agree_on_is_left_alone()
    {
        var plan = StopReconciler.Plan([Open(1, 7, StopCode.Mechanical, 0)], [Stopped(7, StopCode.Mechanical, 20)]);

        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void A_stop_that_ended_while_nobody_was_writing_is_closed_when_the_machine_started_running()
    {
        var plan = StopReconciler.Plan([Open(1, 7, StopCode.Mechanical, 0)], [Running(7, 45)]);

        Assert.Equal([(1L, T0.AddSeconds(45))], plan.Close);
        Assert.Empty(plan.Start);
    }

    [Fact]
    public void A_different_stop_replaces_the_stored_one()
    {
        var plan = StopReconciler.Plan([Open(1, 7, StopCode.Mechanical, 0)], [Stopped(7, StopCode.Doffing, 50)]);

        Assert.Equal([(1L, T0.AddSeconds(50))], plan.Close);
        var start = Assert.Single(plan.Start);
        Assert.Equal(new StopTransition(StopTransitionKind.Started, 7, T0.AddSeconds(50), MachineState.Idle, StopCode.Doffing), start);
    }

    [Fact]
    public void A_stop_that_began_during_the_handover_is_recorded()
    {
        var plan = StopReconciler.Plan([], [Stopped(8, StopCode.Electrical, 12), Running(9, 0)]);

        Assert.Equal(8, Assert.Single(plan.Start).MachineId);
        Assert.Empty(plan.Close);
    }

    [Fact]
    public void Stops_of_machines_not_heard_from_are_closed_at_their_last_stored_reading()
    {
        var plan = StopReconciler.Plan([Open(1, 7, StopCode.Mechanical, 0), Open(2, 9, StopCode.QualityStop, 5)], [Running(9, 60)]);

        Assert.Equal([1L], plan.CloseAtLastReading);
        Assert.Equal([(2L, T0.AddSeconds(60))], plan.Close);
    }

    [Fact]
    public void A_stop_is_never_closed_before_it_started()
    {
        var plan = StopReconciler.Plan([Open(1, 7, StopCode.Mechanical, 100)], [Running(7, 40)]);

        Assert.Equal([(1L, T0.AddSeconds(100))], plan.Close);
    }

    [Fact]
    public void The_tracker_reports_open_stops_and_since_when_machines_run()
    {
        var tracker = new StopTracker();
        void Read(int machine, int second, StopCode code) => tracker.Observe(new TelemetryMessage(
            machine, T0.AddSeconds(second), StopCodes.StateFor(code), code, 0, 0, 0, 40, 55));

        Read(1, 0, StopCode.None);
        Read(1, 10, StopCode.Mechanical);
        Read(2, 0, StopCode.Mechanical);
        Read(2, 20, StopCode.None);

        var snapshot = tracker.Snapshot().ToDictionary(m => m.MachineId);
        Assert.Equal(StopCode.Mechanical, snapshot[1].OpenCode);
        Assert.Equal(T0.AddSeconds(10), snapshot[1].OpenSince);
        Assert.Null(snapshot[1].RunningSince);
        Assert.Null(snapshot[2].OpenCode);
        Assert.Equal(T0.AddSeconds(20), snapshot[2].RunningSince);
    }
}
