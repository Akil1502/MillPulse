using MillPulse.Core.Floor;

namespace MillPulse.Api.Data;

/// <summary>
/// One machine's counters for one minute, summed from raw telemetry by the rollup job. Kept for two weeks: enough
/// for hourly charts and for rebuilding recent shift figures, at a sixtieth of the raw volume.
/// </summary>
public sealed class MachineMinute
{
    public DateTimeOffset Bucket { get; set; }
    public int MachineId { get; set; }

    /// <summary>Readings received. The machines report once a second, so this is seconds of data.</summary>
    public short ReportedSeconds { get; set; }

    public short RunSeconds { get; set; }
    public short PlannedStopSeconds { get; set; }
    public short BreakdownSeconds { get; set; }
    public double OutputKg { get; set; }
    public double WasteKg { get; set; }
    public int Breaks { get; set; }

    /// <summary>The hottest motor reading in the minute; empty for minutes rolled up before it was kept.</summary>
    public float? MaxTemperatureC { get; set; }

    /// <summary>The average room humidity the machine reported in the minute.</summary>
    public float? HumidityPct { get; set; }
}

/// <summary>One machine's counters for one shift. Kept indefinitely: this is what shift reports read.</summary>
public sealed class MachineShift
{
    public DateTimeOffset ShiftStart { get; set; }
    public int MachineId { get; set; }
    public DateTimeOffset ShiftEnd { get; set; }
    public DateOnly ProductionDate { get; set; }
    public required string ShiftName { get; set; }
    public int ReportedSeconds { get; set; }
    public int RunSeconds { get; set; }
    public int PlannedStopSeconds { get; set; }
    public int BreakdownSeconds { get; set; }
    public double OutputKg { get; set; }
    public double WasteKg { get; set; }
    public int Breaks { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// One stop of one machine, from its first stopped reading until it ran again. The machine's controller suggests a
/// reason; an operator on the floor confirms or corrects it.
/// </summary>
public sealed class DowntimeEvent
{
    public long Id { get; set; }
    public int MachineId { get; set; }
    public Machine Machine { get; set; } = null!;
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>Null while the machine is still stopped.</summary>
    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>Idle for a planned stop, Stopped for a breakdown, as the machine reported it.</summary>
    public MachineState State { get; set; }

    public StopCode ReportedCode { get; set; }
    public StopCode? ConfirmedCode { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }
    public int? ConfirmedById { get; set; }
    public User? ConfirmedBy { get; set; }

    public StopCode Reason => ConfirmedCode ?? ReportedCode;
}

/// <summary>How far a background job has got, so it can resume after a restart.</summary>
public sealed class JobWatermark
{
    public required string Name { get; set; }
    public DateTimeOffset Watermark { get; set; }
}
