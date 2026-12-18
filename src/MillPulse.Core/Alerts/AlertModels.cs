namespace MillPulse.Core.Alerts;

/// <summary>What an alert watches.</summary>
public enum AlertRule
{
    /// <summary>A section's end breaks (or clearer cuts) well above their normal rate.</summary>
    EndBreaks = 1,
    /// <summary>A section's room humidity outside its band.</summary>
    Humidity = 2,
    /// <summary>A machine's motor running hotter than normal, usually a bearing or motor fault on its way.</summary>
    MotorTemperature = 3,
    /// <summary>A machine breaking down again and again.</summary>
    RepeatedStops = 4,
}

public enum AlertSeverity
{
    Warning = 1,
    Critical = 2,
}

/// <summary>A problem the rules see right now, on one machine or in one section.</summary>
/// <param name="Value">The measured value, for example the motor temperature in °C.</param>
/// <param name="Limit">The limit it crossed.</param>
public sealed record AlertCondition(
    AlertRule Rule,
    AlertSeverity Severity,
    string SectionCode,
    int? MachineId,
    double Value,
    double Limit,
    string Message)
{
    /// <summary>What the alert is about. There is at most one open alert per rule and subject.</summary>
    public string SubjectKey => SubjectKeyFor(SectionCode, MachineId);

    public static string SubjectKeyFor(string sectionCode, int? machineId) =>
        machineId is { } id ? $"machine:{id}" : $"section:{sectionCode}";
}

/// <summary>
/// Limits for the alert rules. Each rule must hold for a while before it raises an alert, and clears only well
/// inside its limit (hysteresis), so an alert does not flicker on and off around the limit.
/// </summary>
public sealed class AlertRuleOptions
{
    /// <summary>A section's breaks, as a multiple of their normal rate, that raise an alert.</summary>
    public double EndBreaksRatio { get; init; } = 1.25;
    public double EndBreaksClearRatio { get; init; } = 1.1;
    public double EndBreaksCriticalRatio { get; init; } = 1.6;

    /// <summary>
    /// The rule needs this many expected breaks an hour among the running machines, or the rate is too noisy to
    /// judge. In practice that means ring spinning and winding, where breaks matter most.
    /// </summary>
    public double EndBreaksMinExpectedPerHour { get; init; } = 500;
    public TimeSpan EndBreaksFor { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>Percentage points away from the section's humidity set point.</summary>
    public double HumidityBand { get; init; } = 5;
    public double HumidityClearBand { get; init; } = 3.5;
    public double HumidityCriticalBand { get; init; } = 10;
    public TimeSpan HumidityFor { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Degrees above the machine kind's normal running temperature.</summary>
    public double TemperatureRiseC { get; init; } = 10;
    public double TemperatureClearRiseC { get; init; } = 6;
    public double TemperatureCriticalRiseC { get; init; } = 25;
    public TimeSpan TemperatureFor { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>Breakdowns of one machine within <see cref="RepeatedStopsWindow"/> that raise an alert.</summary>
    public int RepeatedStops { get; init; } = 3;
    public int RepeatedStopsCritical { get; init; } = 5;
    public TimeSpan RepeatedStopsWindow { get; init; } = TimeSpan.FromMinutes(30);
}
