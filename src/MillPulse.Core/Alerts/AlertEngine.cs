using System.Collections.Frozen;
using System.Globalization;
using MillPulse.Core.Downtime;
using MillPulse.Core.Floor;
using MillPulse.Core.Live;

namespace MillPulse.Core.Alerts;

/// <summary>
/// Evaluates the alert rules against the live floor. <see cref="Evaluate"/> is called every few seconds with the
/// latest machine states and returns every condition that holds now; the caller turns new ones into alerts and
/// resolves alerts whose condition has gone.
/// <para>
/// A rule that cannot be judged keeps its last answer: a machine that goes offline or stops keeps its temperature
/// alert, so an alert is never resolved just because there was nothing to measure.
/// </para>
/// Thread-safe: stops are observed on the ingestion thread, evaluation runs on a timer.
/// </summary>
public sealed class AlertEngine(AlertRuleOptions? options = null)
{
    private static readonly TimeSpan TrendWindow = TimeSpan.FromMinutes(3);
    private static readonly CultureInfo Text = CultureInfo.InvariantCulture;

    private readonly AlertRuleOptions _options = options ?? new AlertRuleOptions();
    private readonly Lock _gate = new();
    private FrozenDictionary<int, MachineInfo> _machines = FrozenDictionary<int, MachineInfo>.Empty;
    private readonly Dictionary<int, Queue<DateTimeOffset>> _breakdowns = [];
    private readonly Dictionary<int, Queue<(DateTimeOffset At, double C)>> _temperatures = [];
    private readonly Dictionary<(AlertRule Rule, string Subject), RuleState> _states = [];

    public AlertRuleOptions Options => _options;

    public void Load(IEnumerable<MachineInfo> machines)
    {
        lock (_gate)
        {
            _machines = machines.ToFrozenDictionary(m => m.Id);
        }
    }

    /// <summary>Counts breakdowns for the repeated-stops rule. Power cuts and planned stops are not breakdowns.</summary>
    public void ObserveStop(StopTransition transition)
    {
        if (transition is not { Kind: StopTransitionKind.Started, State: MachineState.Stopped }
            || transition.Code == StopCode.PowerFailure)
        {
            return;
        }

        lock (_gate)
        {
            if (!_breakdowns.TryGetValue(transition.MachineId, out var starts))
            {
                _breakdowns[transition.MachineId] = starts = new Queue<DateTimeOffset>();
            }

            starts.Enqueue(transition.At);
        }
    }

    public IReadOnlyList<AlertCondition> Evaluate(IEnumerable<MachineSnapshot> machines, DateTimeOffset now)
    {
        var live = machines.ToDictionary(m => m.Id);
        var conditions = new List<AlertCondition>();
        lock (_gate)
        {
            foreach (var machine in _machines.Values)
            {
                live.TryGetValue(machine.Id, out var snapshot);
                Add(conditions, MotorTemperature(machine, snapshot, now));
                Add(conditions, RepeatedStops(machine, now));
            }

            foreach (var section in _machines.Values.GroupBy(m => m.SectionCode))
            {
                var reporting = section
                    .Select(m => (Info: m, Live: live.GetValueOrDefault(m.Id)))
                    .Where(m => m.Live is { State: not MachineState.Offline })
                    .ToList();
                Add(conditions, Humidity(section.Key, section.First().Kind, reporting, now));
                Add(conditions, EndBreaks(section.Key, section.First().Kind, reporting, now));
            }
        }

        return conditions;
    }

    private AlertCondition? MotorTemperature(MachineInfo machine, MachineSnapshot? snapshot, DateTimeOffset now)
    {
        var key = (AlertRule.MotorTemperature, AlertCondition.SubjectKeyFor(machine.SectionCode, machine.Id));
        if (snapshot is not { State: MachineState.Running })
        {
            // A stopped motor cools down, but that does not mean the fault is fixed.
            return Hold(key);
        }

        var normal = MachineProfile.For(machine.Kind).RunningTemperatureC;
        var rise = snapshot.TemperatureC - normal;
        var trend = Trend(machine.Id, now, snapshot.TemperatureC);
        return Step(key, now,
            breach: rise >= _options.TemperatureRiseC,
            clear: rise < _options.TemperatureClearRiseC,
            holdFor: _options.TemperatureFor,
            build: () => new AlertCondition(
                AlertRule.MotorTemperature,
                rise >= _options.TemperatureCriticalRiseC ? AlertSeverity.Critical : AlertSeverity.Warning,
                machine.SectionCode,
                machine.Id,
                snapshot.TemperatureC,
                normal + _options.TemperatureRiseC,
                rise > 0
                    ? string.Create(Text, $"Motor at {snapshot.TemperatureC:0.0} °C, {rise:0.0} °C above normal")
                        + (trend >= 0.5 ? string.Create(Text, $", rising {trend:0.0} °C a minute") : "")
                        + "."
                    : string.Create(Text, $"Motor back to {snapshot.TemperatureC:0.0} °C, within normal.")));
    }

    private AlertCondition? RepeatedStops(MachineInfo machine, DateTimeOffset now)
    {
        var count = 0;
        if (_breakdowns.TryGetValue(machine.Id, out var starts))
        {
            while (starts.Count > 0 && now - starts.Peek() > _options.RepeatedStopsWindow)
            {
                starts.Dequeue();
            }

            count = starts.Count;
        }

        var minutes = _options.RepeatedStopsWindow.TotalMinutes;
        return Step((AlertRule.RepeatedStops, AlertCondition.SubjectKeyFor(machine.SectionCode, machine.Id)), now,
            breach: count >= _options.RepeatedStops,
            clear: count < _options.RepeatedStops,
            holdFor: TimeSpan.Zero,
            build: () => new AlertCondition(
                AlertRule.RepeatedStops,
                count >= _options.RepeatedStopsCritical ? AlertSeverity.Critical : AlertSeverity.Warning,
                machine.SectionCode,
                machine.Id,
                count,
                _options.RepeatedStops,
                string.Create(Text, $"{count} breakdowns in the last {minutes:0} minutes.")));
    }

    private AlertCondition? Humidity(
        string sectionCode, MachineKind kind, List<(MachineInfo Info, MachineSnapshot? Live)> reporting, DateTimeOffset now)
    {
        var key = (AlertRule.Humidity, AlertCondition.SubjectKeyFor(sectionCode, null));
        if (reporting.Count == 0)
        {
            return Hold(key);
        }

        var humidity = reporting.Average(m => m.Live!.HumidityPct);
        var target = MachineProfile.For(kind).TargetHumidityPct;
        var deviation = humidity - target;
        var direction = deviation > 0 ? "above" : "below";
        return Step(key, now,
            breach: Math.Abs(deviation) >= _options.HumidityBand,
            clear: Math.Abs(deviation) < _options.HumidityClearBand,
            holdFor: _options.HumidityFor,
            build: () => new AlertCondition(
                AlertRule.Humidity,
                Math.Abs(deviation) >= _options.HumidityCriticalBand ? AlertSeverity.Critical : AlertSeverity.Warning,
                sectionCode,
                null,
                Math.Round(humidity, 1),
                target + Math.Sign(deviation) * _options.HumidityBand,
                string.Create(Text,
                    $"Humidity {humidity:0.0}%, {Math.Abs(deviation):0.0} points {direction} the {target:0}% set point.")));
    }

    private AlertCondition? EndBreaks(
        string sectionCode, MachineKind kind, List<(MachineInfo Info, MachineSnapshot? Live)> reporting, DateTimeOffset now)
    {
        var key = (AlertRule.EndBreaks, AlertCondition.SubjectKeyFor(sectionCode, null));
        var profile = MachineProfile.For(kind);
        var running = reporting.Where(m => m.Live!.State == MachineState.Running).ToList();
        var expected = running.Count * profile.BreaksPerHour;
        if (expected < _options.EndBreaksMinExpectedPerHour)
        {
            return Hold(key);
        }

        var actual = running.Sum(m => m.Live!.BreaksPerHour);
        var ratio = actual / expected;
        return Step(key, now,
            breach: ratio >= _options.EndBreaksRatio,
            clear: ratio < _options.EndBreaksClearRatio,
            holdFor: _options.EndBreaksFor,
            build: () => new AlertCondition(
                AlertRule.EndBreaks,
                ratio >= _options.EndBreaksCriticalRatio ? AlertSeverity.Critical : AlertSeverity.Warning,
                sectionCode,
                null,
                Math.Round(ratio, 2),
                _options.EndBreaksRatio,
                string.Create(Text,
                    $"{profile.BreaksLabel} at {ratio:0.0}× the normal rate: {actual:#,0} an hour against {expected:#,0}.")));
    }

    /// <summary>Degrees per minute over the last few minutes of readings, from the oldest to the newest.</summary>
    private double Trend(int machineId, DateTimeOffset now, double temperatureC)
    {
        if (!_temperatures.TryGetValue(machineId, out var samples))
        {
            _temperatures[machineId] = samples = new Queue<(DateTimeOffset, double)>();
        }

        samples.Enqueue((now, temperatureC));
        while (now - samples.Peek().At > TrendWindow)
        {
            samples.Dequeue();
        }

        var (firstAt, firstC) = samples.Peek();
        var minutes = (now - firstAt).TotalMinutes;
        return minutes >= 0.5 ? (temperatureC - firstC) / minutes : 0;
    }

    /// <summary>
    /// Raises once <paramref name="breach"/> has held for <paramref name="holdFor"/>, and clears once
    /// <paramref name="clear"/> has held as long. While active, severity can rise but does not fall.
    /// </summary>
    private AlertCondition? Step(
        (AlertRule, string) key, DateTimeOffset now, bool breach, bool clear, TimeSpan holdFor, Func<AlertCondition> build)
    {
        if (!_states.TryGetValue(key, out var state))
        {
            _states[key] = state = new RuleState();
        }

        if (!state.Active)
        {
            if (breach)
            {
                state.BreachSince ??= now;
                if (now - state.BreachSince >= holdFor)
                {
                    state.Active = true;
                    state.ClearSince = null;
                }
            }
            else
            {
                state.BreachSince = null;
            }
        }
        else if (clear)
        {
            state.ClearSince ??= now;
            if (now - state.ClearSince >= holdFor)
            {
                state.Active = false;
                state.BreachSince = null;
                state.Last = null;
            }
        }
        else
        {
            state.ClearSince = null;
        }

        if (!state.Active)
        {
            return null;
        }

        var condition = build();
        if (state.Last is { Severity: AlertSeverity.Critical } && condition.Severity == AlertSeverity.Warning)
        {
            condition = condition with { Severity = AlertSeverity.Critical };
        }

        state.Last = condition;
        return condition;
    }

    private AlertCondition? Hold((AlertRule, string) key) =>
        _states.TryGetValue(key, out var state) && state.Active ? state.Last : null;

    private static void Add(List<AlertCondition> conditions, AlertCondition? condition)
    {
        if (condition is not null)
        {
            conditions.Add(condition);
        }
    }

    private sealed class RuleState
    {
        public bool Active;
        public DateTimeOffset? BreachSince;
        public DateTimeOffset? ClearSince;
        public AlertCondition? Last;
    }
}
