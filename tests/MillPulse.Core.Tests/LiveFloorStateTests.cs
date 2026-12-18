using Microsoft.Extensions.Time.Testing;
using MillPulse.Core.Floor;
using MillPulse.Core.Live;
using MillPulse.Core.Shifts;
using MillPulse.Core.Telemetry;

namespace MillPulse.Core.Tests;

public sealed class LiveFloorStateTests
{
    private static readonly TimeSpan Ist = TimeSpan.FromHours(5.5);
    private static readonly MachineInfo Ring1 = new(1, "RA-01", "RA", MachineKind.RingFrame, 19_000, 26);
    private static readonly MachineInfo Card1 = new(2, "CD-01", "CD", MachineKind.Card, 220, 165);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 10, 0, 0, Ist));
    private readonly LiveFloorState _floor;

    public LiveFloorStateTests()
    {
        _floor = new LiveFloorState(new ShiftCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata")), _time);
        _floor.Load([Ring1, Card1]);
    }

    private TelemetryMessage Reading(
        MachineInfo machine, double speedRatio = 0.97, MachineState state = MachineState.Running,
        StopCode stopCode = StopCode.None, double seconds = 1, DateTimeOffset? at = null)
    {
        var running = state == MachineState.Running;
        return new TelemetryMessage(
            machine.Id,
            at ?? _time.GetUtcNow(),
            state,
            stopCode,
            running ? machine.RatedSpeed * speedRatio : 0,
            running ? machine.RatedOutputKgPerHour * speedRatio * seconds / 3600 : 0,
            0,
            40,
            55);
    }

    /// <summary>Feeds one reading per second for the given time.</summary>
    private void Run(MachineInfo machine, TimeSpan duration, double speedRatio = 0.97,
        MachineState state = MachineState.Running, StopCode stopCode = StopCode.None)
    {
        for (var elapsed = TimeSpan.Zero; elapsed < duration; elapsed += TimeSpan.FromSeconds(1))
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            _floor.Apply(Reading(machine, speedRatio, state, stopCode));
        }
    }

    [Fact]
    public void Machines_are_offline_until_their_first_reading()
    {
        Assert.All(_floor.Snapshot(), m => Assert.Equal(MachineState.Offline, m.State));
        Assert.Equal(2, _floor.Totals().Offline);
    }

    [Fact]
    public void Unknown_machines_are_rejected()
    {
        var stranger = Ring1 with { Id = 99 };

        Assert.False(_floor.Apply(Reading(stranger)));
    }

    [Fact]
    public void Efficiency_tracks_output_against_rated_output()
    {
        Run(Ring1, TimeSpan.FromMinutes(10), speedRatio: 0.9);

        var ring = _floor.Snapshot().Single(m => m.Id == Ring1.Id);
        Assert.Equal(MachineState.Running, ring.State);
        Assert.Equal(0.9, ring.Efficiency, precision: 2);
    }

    [Fact]
    public void Efficiency_falls_gradually_after_a_stop_while_state_changes_at_once()
    {
        Run(Ring1, TimeSpan.FromMinutes(10));
        Run(Ring1, TimeSpan.FromSeconds(30), state: MachineState.Stopped, stopCode: StopCode.Mechanical);

        var ring = _floor.Snapshot().Single(m => m.Id == Ring1.Id);
        Assert.Equal(MachineState.Stopped, ring.State);
        Assert.Equal(StopCode.Mechanical, ring.StopCode);
        Assert.InRange(ring.Efficiency, 0.5, 0.9);
    }

    [Fact]
    public void Collect_changes_sends_each_machine_once_until_something_changes()
    {
        Run(Ring1, TimeSpan.FromSeconds(5));

        Assert.Single(_floor.CollectChanges(), m => m.Id == Ring1.Id);
        Assert.DoesNotContain(_floor.CollectChanges(), m => m.Id == Ring1.Id);

        _time.Advance(TimeSpan.FromSeconds(1));
        _floor.Apply(Reading(Ring1, state: MachineState.Idle, stopCode: StopCode.Doffing));

        var change = Assert.Single(_floor.CollectChanges(), m => m.Id == Ring1.Id);
        Assert.Equal(MachineState.Idle, change.State);
    }

    [Fact]
    public void Collect_changes_resends_unchanged_machines_as_a_heartbeat()
    {
        // A steady machine, with a breaks average so slow it cannot drift past its threshold during the test.
        var floor = new LiveFloorState(
            new ShiftCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata")), _time,
            new LiveFloorOptions { Heartbeat = TimeSpan.FromSeconds(5), BreaksWindow = TimeSpan.FromDays(1) });
        floor.Load([Ring1]);
        void Feed(int seconds)
        {
            for (var i = 0; i < seconds; i++)
            {
                _time.Advance(TimeSpan.FromSeconds(1));
                floor.Apply(Reading(Ring1));
            }
        }

        Feed(3);
        floor.CollectChanges();
        Feed(3);
        Assert.DoesNotContain(floor.CollectChanges(), m => m.Id == Ring1.Id);

        Feed(3);
        Assert.Contains(floor.CollectChanges(), m => m.Id == Ring1.Id);
    }

    [Fact]
    public void Machines_that_stop_reporting_go_offline()
    {
        Run(Ring1, TimeSpan.FromSeconds(3));

        _time.Advance(TimeSpan.FromSeconds(11));

        var ring = Assert.Single(_floor.CollectChanges(), m => m.Id == Ring1.Id);
        Assert.Equal(MachineState.Offline, ring.State);
        Assert.Equal(0, ring.Speed);
    }

    [Fact]
    public void Late_readings_are_ignored()
    {
        Run(Ring1, TimeSpan.FromSeconds(3));
        var late = Reading(Ring1, state: MachineState.Stopped, stopCode: StopCode.Electrical, at: _time.GetUtcNow().AddSeconds(-2));

        Assert.True(_floor.Apply(late));

        Assert.Equal(MachineState.Running, _floor.Snapshot().Single(m => m.Id == Ring1.Id).State);
    }

    [Fact]
    public void Totals_count_states_and_only_ring_frames_count_as_yarn()
    {
        Run(Ring1, TimeSpan.FromMinutes(1), speedRatio: 1);
        Run(Card1, TimeSpan.FromSeconds(5), state: MachineState.Stopped, stopCode: StopCode.Mechanical);

        var totals = _floor.Totals();

        Assert.Equal(1, totals.Running);
        Assert.Equal(1, totals.Stopped);
        Assert.Equal(0, totals.Offline);
        Assert.Equal("A", totals.ShiftName);
        Assert.Equal(26.0 / 60, totals.ShiftYarnKg, precision: 1);
        Assert.InRange(totals.YarnKgPerHour, 20, 27);
    }

    [Fact]
    public void Shift_production_resets_when_the_next_shift_starts()
    {
        _floor.SeedShiftOutput(new ShiftCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata")).ShiftAt(_time.GetUtcNow()), 500);
        Assert.Equal(500, _floor.Totals().ShiftYarnKg);

        _time.SetUtcNow(new DateTimeOffset(2026, 12, 17, 14, 0, 5, Ist));
        _floor.Apply(Reading(Ring1));

        var totals = _floor.Totals();
        Assert.Equal("B", totals.ShiftName);
        Assert.True(totals.ShiftYarnKg < 1);
    }

    [Theory]
    [InlineData(0.010, false)]
    [InlineData(0.024, false)]
    [InlineData(0.025, true)]
    public void Speed_jitter_within_two_and_a_half_percent_of_rated_is_not_sent(double change, bool significant)
    {
        var before = new MachineSnapshot(1, MachineState.Running, StopCode.None, DateTimeOffset.UnixEpoch, Ring1.RatedSpeed * 0.95, 0.95, 45, 44, 55);
        var after = before with { Speed = before.Speed + Ring1.RatedSpeed * change };

        Assert.Equal(significant, LiveFloorState.IsSignificant(before, after, Ring1));
    }
}
