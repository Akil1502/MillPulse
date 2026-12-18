using MillPulse.Core.Alerts;
using MillPulse.Core.Downtime;
using MillPulse.Core.Floor;
using MillPulse.Core.Live;

namespace MillPulse.Core.Tests;

public sealed class AlertEngineTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);
    private static readonly MachineProfile Ring = MachineProfile.For(MachineKind.RingFrame);
    private static readonly MachineProfile Card = MachineProfile.For(MachineKind.Card);

    // 20 ring frames (ids 1-20) in RA, 5 cards (ids 101-105) in CD.
    private static readonly MachineInfo[] Machines =
    [
        .. Enumerable.Range(1, 20).Select(i => new MachineInfo(i, $"RA-{i:00}", "RA", MachineKind.RingFrame, 19_000, 26)),
        .. Enumerable.Range(101, 5).Select(i => new MachineInfo(i, $"CD-{i - 100:00}", "CD", MachineKind.Card, 220, 165)),
    ];

    private readonly AlertEngine _engine = new();

    public AlertEngineTests() => _engine.Load(Machines);

    private static MachineSnapshot Normal(MachineInfo m, MachineState state = MachineState.Running) => new(
        m.Id, state, state == MachineState.Running ? StopCode.None : StopCode.Mechanical, T0, 0, 0.95,
        MachineProfile.For(m.Kind).BreaksPerHour, MachineProfile.For(m.Kind).RunningTemperatureC,
        MachineProfile.For(m.Kind).TargetHumidityPct);

    /// <summary>Every machine normal, with changes applied to some.</summary>
    private IReadOnlyList<AlertCondition> At(int second, Func<MachineSnapshot, MachineSnapshot>? change = null) =>
        _engine.Evaluate(Machines.Select(m => change is null ? Normal(m) : change(Normal(m))), T0.AddSeconds(second));

    private static Func<MachineSnapshot, MachineSnapshot> Temperature(int machineId, double celsius, MachineState state = MachineState.Running) =>
        s => s.Id == machineId ? s with { TemperatureC = celsius, State = state } : s;

    [Fact]
    public void A_normal_floor_raises_nothing()
    {
        for (var second = 0; second < 600; second += 5)
        {
            Assert.Empty(At(second));
        }
    }

    [Fact]
    public void A_hot_motor_raises_an_alert_only_once_it_has_stayed_hot()
    {
        var hot = Ring.RunningTemperatureC + 12;

        Assert.Empty(At(0, Temperature(7, hot)));
        Assert.Empty(At(15, Temperature(7, hot)));
        var alert = Assert.Single(At(20, Temperature(7, hot)));

        Assert.Equal(AlertRule.MotorTemperature, alert.Rule);
        Assert.Equal(AlertSeverity.Warning, alert.Severity);
        Assert.Equal(7, alert.MachineId);
        Assert.Equal("machine:7", alert.SubjectKey);
        Assert.Equal(Ring.RunningTemperatureC + 10, alert.Limit);
        Assert.StartsWith("Motor at 57.0 °C, 12.0 °C above normal", alert.Message);
    }

    [Fact]
    public void A_short_spike_raises_nothing()
    {
        At(0, Temperature(7, Ring.RunningTemperatureC + 15));
        At(10, Temperature(7, Ring.RunningTemperatureC + 15));

        Assert.Empty(At(20));
        Assert.Empty(At(40, Temperature(7, Ring.RunningTemperatureC + 15)));
    }

    [Fact]
    public void The_message_says_when_the_temperature_is_climbing_and_critical_heat_raises_the_severity()
    {
        for (var second = 0; second <= 120; second += 10)
        {
            At(second, Temperature(7, Ring.RunningTemperatureC + 10 + second / 10.0));
        }

        var climbing = Assert.Single(At(130, Temperature(7, Ring.RunningTemperatureC + 23)));
        Assert.Contains("rising 6.0 °C a minute", climbing.Message);
        Assert.Equal(AlertSeverity.Warning, climbing.Severity);

        var critical = Assert.Single(At(140, Temperature(7, Ring.RunningTemperatureC + 26)));
        Assert.Equal(AlertSeverity.Critical, critical.Severity);

        var cooler = Assert.Single(At(150, Temperature(7, Ring.RunningTemperatureC + 15)));
        Assert.Equal(AlertSeverity.Critical, cooler.Severity);
    }

    [Fact]
    public void A_temperature_alert_clears_only_well_below_the_limit_and_after_a_while()
    {
        At(0, Temperature(7, Ring.RunningTemperatureC + 12));
        At(20, Temperature(7, Ring.RunningTemperatureC + 12));

        Assert.Single(At(30, Temperature(7, Ring.RunningTemperatureC + 8)));
        Assert.Single(At(40, Temperature(7, Ring.RunningTemperatureC + 3)));
        Assert.Equal("Motor back to 43.0 °C, within normal.", Assert.Single(At(50, Temperature(7, Ring.RunningTemperatureC - 2))).Message);
        Assert.Single(At(55, Temperature(7, Ring.RunningTemperatureC - 2)));
        Assert.Empty(At(60, Temperature(7, Ring.RunningTemperatureC - 2)));
    }

    [Theory]
    [InlineData(MachineState.Stopped)]
    [InlineData(MachineState.Offline)]
    public void A_machine_that_stops_or_goes_quiet_keeps_its_temperature_alert(MachineState state)
    {
        At(0, Temperature(7, Ring.RunningTemperatureC + 12));
        At(20, Temperature(7, Ring.RunningTemperatureC + 12));

        var kept = Assert.Single(At(600, Temperature(7, 31, state)));

        Assert.Equal(AlertRule.MotorTemperature, kept.Rule);
        Assert.Equal(Ring.RunningTemperatureC + 12, kept.Value);
    }

    [Fact]
    public void Humidity_away_from_the_set_point_raises_a_section_alert()
    {
        Func<MachineSnapshot, MachineSnapshot> humid(double pct) => s => s.Id <= 20 ? s with { HumidityPct = pct } : s;

        Assert.Empty(At(0, humid(62)));
        var warning = Assert.Single(At(30, humid(62)));
        Assert.Equal(AlertRule.Humidity, warning.Rule);
        Assert.Null(warning.MachineId);
        Assert.Equal("section:RA", warning.SubjectKey);
        Assert.Equal(AlertSeverity.Warning, warning.Severity);
        Assert.Equal(60, warning.Limit);
        Assert.Equal("Humidity 62.0%, 7.0 points above the 55% set point.", warning.Message);

        Assert.Equal(AlertSeverity.Critical, Assert.Single(At(35, humid(66))).Severity);
        Assert.Single(At(40, humid(57)));
        Assert.Empty(At(70, humid(57)));
    }

    [Fact]
    public void Dry_air_is_reported_below_the_set_point()
    {
        At(0, s => s.Id <= 20 ? s with { HumidityPct = 48 } : s);

        var alert = Assert.Single(At(30, s => s.Id <= 20 ? s with { HumidityPct = 48 } : s));

        Assert.Equal(50, alert.Limit);
        Assert.Contains("7.0 points below", alert.Message);
    }

    [Fact]
    public void Many_end_breaks_in_a_busy_section_raise_an_alert_after_a_minute()
    {
        Func<MachineSnapshot, MachineSnapshot> breaks(double ratio) =>
            s => s.Id <= 20 ? s with { BreaksPerHour = Ring.BreaksPerHour * ratio } : s;

        Assert.Empty(At(0, breaks(1.4)));
        Assert.Empty(At(55, breaks(1.4)));
        var alert = Assert.Single(At(60, breaks(1.4)));

        Assert.Equal(AlertRule.EndBreaks, alert.Rule);
        Assert.Equal("section:RA", alert.SubjectKey);
        Assert.Equal(1.4, alert.Value);
        Assert.Equal("End breaks at 1.4× the normal rate: 1,260 an hour against 900.", alert.Message);
    }

    [Fact]
    public void Breaks_are_not_judged_where_they_are_too_rare_to_measure()
    {
        Func<MachineSnapshot, MachineSnapshot> cardsBreaking = s => s.Id > 100 ? s with { BreaksPerHour = Card.BreaksPerHour * 10 } : s;

        At(0, cardsBreaking);

        Assert.Empty(At(120, cardsBreaking));
    }

    [Fact]
    public void Three_breakdowns_in_half_an_hour_raise_an_alert_that_clears_as_they_age()
    {
        void Stop(int minute, StopCode code) => _engine.ObserveStop(
            new StopTransition(StopTransitionKind.Started, 3, T0.AddMinutes(minute), StopCodes.StateFor(code), code));

        Stop(0, StopCode.Mechanical);
        Stop(5, StopCode.PowerFailure);
        Stop(8, StopCode.Doffing);
        Stop(10, StopCode.Electrical);
        Assert.Empty(At(10 * 60));

        Stop(20, StopCode.MaterialShortage);
        var alert = Assert.Single(At(20 * 60));
        Assert.Equal(AlertRule.RepeatedStops, alert.Rule);
        Assert.Equal(3, alert.MachineId);
        Assert.Equal(3, alert.Value);
        Assert.Equal("3 breakdowns in the last 30 minutes.", alert.Message);

        Assert.Single(At(29 * 60));
        Assert.Empty(At(31 * 60));
    }
}
