using MillPulse.Core.Floor;

namespace MillPulse.Core.Maintenance;

/// <param name="Failures">Equipment failures that started in the period, including any not yet fixed.</param>
/// <param name="MtbfHours">Mean time between failures: running hours per failure. Empty with no failures.</param>
/// <param name="MttrMinutes">Mean time to repair: average length of the failures that have ended. Empty with none.</param>
public sealed record ReliabilityFigures(
    int Failures, double RunHours, double RepairHours, double? MtbfHours, double? MttrMinutes);

public static class Reliability
{
    /// <summary>
    /// Failures are stops a fitter or an electrician has to fix. Waiting for material, quality stops, power cuts
    /// and planned stops say nothing about the machine's own reliability.
    /// </summary>
    public static bool IsFailure(StopCode reason) => reason is StopCode.Mechanical or StopCode.Electrical;

    /// <param name="runSeconds">Time the machine ran in the period.</param>
    /// <param name="failures">Failures that started in the period.</param>
    /// <param name="repairTimes">How long each failure that has ended lasted.</param>
    public static ReliabilityFigures Compute(double runSeconds, int failures, IReadOnlyCollection<TimeSpan> repairTimes)
    {
        var runHours = runSeconds / 3600;
        var repairHours = repairTimes.Sum(t => t.TotalHours);
        return new ReliabilityFigures(
            failures,
            runHours,
            repairHours,
            failures > 0 ? runHours / failures : null,
            repairTimes.Count > 0 ? repairTimes.Average(t => t.TotalMinutes) : null);
    }
}
