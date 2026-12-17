using MillPulse.Core.Floor;
using MillPulse.Core.Oee;

namespace MillPulse.Api.Reporting;

/// <summary>OEE and its parts, plus where the planned time went, in hours.</summary>
public sealed record OeeDto(
    double Oee,
    double Availability,
    double? Performance,
    double? Quality,
    double PlannedHours,
    double FullyProductiveHours,
    double DowntimeLossHours,
    double SpeedLossHours,
    double QualityLossHours)
{
    public static OeeDto From(OeeTimes times) => new(
        Math.Round(times.Oee, 4),
        Math.Round(times.Availability, 4),
        times.Performance is { } p ? Math.Round(p, 4) : null,
        times.Quality is { } q ? Math.Round(q, 4) : null,
        Hours(times.PlannedSeconds),
        Hours(times.FullyProductiveSeconds),
        Hours(times.DowntimeLossSeconds),
        Hours(times.SpeedLossSeconds),
        Hours(times.QualityLossSeconds));

    private static double Hours(double seconds) => Math.Round(seconds / 3600, 2);
}

public sealed record ShiftSummaryDto(DateOnly Date, string Shift, DateTimeOffset Start, DateTimeOffset End, double? Oee);

public sealed record SectionReportDto(
    string Code,
    string Name,
    MachineKind Kind,
    int Machines,
    OeeDto Oee,
    double OutputKg,
    double WasteKg);

public sealed record HourReportDto(int Hour, DateTimeOffset Start, double? Oee, double? Availability, double YarnKg);

/// <param name="ConfirmedShare">
/// Of this reason's stop time that operators are asked to explain (breakdowns over a minute), the share they confirmed;
/// null when none of it needed asking, as for planned stops and power cuts.
/// </param>
public sealed record LossReportDto(StopCode Reason, bool Planned, double Minutes, int Stops, double? ConfirmedShare);

public sealed record MachineReportDto(
    int Id,
    string Code,
    string SectionCode,
    OeeDto Oee,
    double OutputKg,
    double WasteKg,
    int Breaks,
    int Stops,
    double DowntimeMinutes,
    StopCode? MainReason);

/// <summary>Everything about one shift: the report page and the Excel export are both made from this.</summary>
/// <param name="DataUntil">Readings up to this time are included. Before the end of the shift while it is running.</param>
/// <param name="ReasonsConfirmed">
/// Share of breakdown time needing a reason that has one confirmed by an operator; null when no stop needed one.
/// </param>
public sealed record ShiftReportDto(
    string PlantName,
    string TimeZone,
    DateOnly Date,
    string Shift,
    DateTimeOffset Start,
    DateTimeOffset End,
    bool InProgress,
    DateTimeOffset DataUntil,
    OeeDto Plant,
    double YarnKg,
    double WasteKg,
    double? ReasonsConfirmed,
    IReadOnlyList<SectionReportDto> Sections,
    IReadOnlyList<HourReportDto> Hours,
    IReadOnlyList<LossReportDto> Losses,
    IReadOnlyList<MachineReportDto> Machines);
