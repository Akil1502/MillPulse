using MillPulse.Core.Floor;

namespace MillPulse.Core.Live;

/// <summary>The static facts about a machine that live state needs: identity and ratings.</summary>
public sealed record MachineInfo(
    int Id,
    string Code,
    string SectionCode,
    MachineKind Kind,
    double RatedSpeed,
    double RatedOutputKgPerHour);

/// <summary>A machine's current state as the floor map shows it.</summary>
/// <param name="Efficiency">Output as a fraction of rated output, averaged over the last couple of minutes.</param>
public sealed record MachineSnapshot(
    int Id,
    MachineState State,
    StopCode StopCode,
    DateTimeOffset StateSince,
    double Speed,
    double Efficiency,
    double BreaksPerHour,
    double TemperatureC,
    double HumidityPct);

/// <summary>Plant-wide figures for the KPI strip.</summary>
/// <param name="Efficiency">Mean efficiency of the machines that are reporting.</param>
/// <param name="YarnKgPerHour">Current production rate at the ring frames, where yarn is made.</param>
/// <param name="ShiftYarnKg">Yarn spun so far in the current shift.</param>
public sealed record FloorTotals(
    DateTimeOffset At,
    int Running,
    int Idle,
    int Stopped,
    int Offline,
    double Efficiency,
    double YarnKgPerHour,
    string ShiftName,
    DateTimeOffset ShiftStart,
    DateTimeOffset ShiftEnd,
    double ShiftYarnKg);

public sealed class LiveFloorOptions
{
    /// <summary>A machine with no telemetry for this long is shown as offline.</summary>
    public TimeSpan StaleAfter { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Averaging window for efficiency and output rate.</summary>
    public TimeSpan EfficiencyWindow { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Averaging window for breaks per hour, which are rare events and need a longer window.</summary>
    public TimeSpan BreaksWindow { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Every machine is re-sent at least this often, even if nothing significant changed. Changes are measured
    /// against what was last sent, so small drifts add up and are sent anyway; this only bounds how stale a value
    /// just under a threshold can get. At 5 seconds it re-sent every machine of a 2,100-machine floor every 5 s.
    /// </summary>
    public TimeSpan Heartbeat { get; init; } = TimeSpan.FromSeconds(60);
}
