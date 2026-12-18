using MillPulse.Api.Maintenance;
using MillPulse.Core.Floor;
using MillPulse.Core.Live;

namespace MillPulse.Api.Floor;

public sealed record FloorLayoutDto(string PlantName, string TimeZone, IReadOnlyList<SectionDto> Sections);

public sealed record SectionDto(
    int Id,
    string Code,
    string Name,
    MachineKind Kind,
    string KindLabel,
    int Columns,
    string SpeedLabel,
    string SpeedUnit,
    string BreaksLabel,
    IReadOnlyList<MachineDto> Machines);

public sealed record MachineDto(int Id, string Code, int Position, double RatedSpeed, double RatedOutputKgPerHour);

/// <summary>What the simulator needs to know about each machine.</summary>
public sealed record CatalogMachineDto(int Id, string Code, string SectionCode, MachineKind Kind);

/// <summary>Everything a newly connected client needs to draw the live floor.</summary>
/// <param name="ServedBy">The API instance the browser is connected to.</param>
public sealed record FloorSnapshotDto(
    IReadOnlyList<MachineSnapshot> Machines, FloorTotals Totals, IReadOnlyList<AlertDto> Alerts, string ServedBy);

/// <summary>Sent to every client twice a second: only the machines that changed, plus fresh totals.</summary>
public sealed record FloorDeltaDto(IReadOnlyList<MachineSnapshot> Machines, FloorTotals Totals);
