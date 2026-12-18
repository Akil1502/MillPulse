using MillPulse.Api.Maintenance;
using MillPulse.Core.Floor;

namespace MillPulse.Api.Replay;

/// <summary>
/// One machine's minutes in a replayed shift, as arrays indexed by minute of the shift (0 = the first minute).
/// A null means the machine sent no data that minute.
/// </summary>
/// <param name="Efficiency">Output as a share of rated output, in thousandths (952 = 95.2%).</param>
/// <param name="Breaks">Breaks counted in the minute.</param>
/// <param name="TemperatureC">The hottest motor reading in the minute.</param>
public sealed record ReplayMachineDto(int Id, int?[] Efficiency, int[] Breaks, double?[] TemperatureC);

/// <summary>A section's average room humidity per minute.</summary>
public sealed record ReplaySectionDto(string Code, double?[] HumidityPct);

/// <summary>A stop, in seconds from the start of the shift. <c>End</c> is empty for a stop still going at the end.</summary>
/// <param name="Code">The reason as an operator confirmed it, or as the machine reported it.</param>
public sealed record ReplayStopDto(int MachineId, int Start, int? End, MachineState State, StopCode Code);

/// <summary>
/// Everything needed to replay a shift in the browser: per-minute figures for every machine, every stop to the
/// second, and the alerts that were open. A whole shift is a few hundred kilobytes, so the browser loads it once
/// and can play and scrub without asking again.
/// </summary>
/// <param name="Minutes">Minutes of the shift that can be replayed: all of it, or up to the last rolled-up minute.</param>
public sealed record ReplayDto(
    DateOnly Date,
    string Shift,
    DateTimeOffset Start,
    DateTimeOffset End,
    DateTimeOffset DataUntil,
    int Minutes,
    bool InProgress,
    bool HasData,
    IReadOnlyList<ReplayMachineDto> Machines,
    IReadOnlyList<ReplaySectionDto> Sections,
    IReadOnlyList<ReplayStopDto> Stops,
    IReadOnlyList<AlertDto> Alerts);
