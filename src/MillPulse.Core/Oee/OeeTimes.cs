namespace MillPulse.Core.Oee;

/// <summary>
/// Overall equipment effectiveness as times, the way the standard OEE loss model defines it:
/// <list type="bullet">
/// <item><b>Planned time</b>: how long the machine was meant to produce (here: every second it reported).</item>
/// <item><b>Run time</b>: planned time minus every stop, planned or not.</item>
/// <item><b>Net run time</b>: how long the output would have taken at rated speed. Running slower loses time.</item>
/// <item><b>Fully productive time</b>: how long the good output (output minus waste) would have taken at rated speed.</item>
/// </list>
/// Availability, performance and quality are the ratios between consecutive times, and OEE is fully productive time
/// over planned time. Because these are times, machines, sections and shifts add up by plain summing, which averaging
/// percentages would not do correctly.
/// </summary>
public readonly record struct OeeTimes(
    double PlannedSeconds,
    double RunSeconds,
    double NetRunSeconds,
    double FullyProductiveSeconds)
{
    public static OeeTimes Zero => default;

    /// <summary>Times for one machine from its counters over a period.</summary>
    public static OeeTimes ForMachine(
        double plannedSeconds, double runSeconds, double outputKg, double wasteKg, double ratedKgPerHour)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ratedKgPerHour);
        var secondsPerKg = 3600 / ratedKgPerHour;
        var goodKg = Math.Max(0, outputKg - wasteKg);
        return new OeeTimes(plannedSeconds, runSeconds, outputKg * secondsPerKg, goodKg * secondsPerKg);
    }

    /// <summary>Run time over planned time.</summary>
    public double Availability => PlannedSeconds > 0 ? RunSeconds / PlannedSeconds : 0;

    /// <summary>Net run time over run time: speed losses. Unknown if the machine never ran.</summary>
    public double? Performance => RunSeconds > 0 ? NetRunSeconds / RunSeconds : null;

    /// <summary>Good output over all output: waste. Unknown if the machine produced nothing.</summary>
    public double? Quality => NetRunSeconds > 0 ? FullyProductiveSeconds / NetRunSeconds : null;

    public double Oee => PlannedSeconds > 0 ? FullyProductiveSeconds / PlannedSeconds : 0;

    /// <summary>Time lost to stops of any kind.</summary>
    public double DowntimeLossSeconds => PlannedSeconds - RunSeconds;

    /// <summary>Time lost by running slower than rated (negative if faster).</summary>
    public double SpeedLossSeconds => RunSeconds - NetRunSeconds;

    /// <summary>Time spent making output that became waste.</summary>
    public double QualityLossSeconds => NetRunSeconds - FullyProductiveSeconds;

    public static OeeTimes operator +(OeeTimes a, OeeTimes b) => new(
        a.PlannedSeconds + b.PlannedSeconds,
        a.RunSeconds + b.RunSeconds,
        a.NetRunSeconds + b.NetRunSeconds,
        a.FullyProductiveSeconds + b.FullyProductiveSeconds);

    public static OeeTimes Sum(IEnumerable<OeeTimes> times) => times.Aggregate(Zero, (total, t) => total + t);
}
