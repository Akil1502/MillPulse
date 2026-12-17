namespace MillPulse.Core.Live;

/// <summary>
/// Exponential moving average over irregular samples: each sample's weight depends on the time since the
/// previous one, so a gap in telemetry does not distort the average.
/// </summary>
internal static class Ema
{
    public static double Next(double current, double sample, TimeSpan elapsed, TimeSpan window)
    {
        var alpha = 1 - Math.Exp(-elapsed.TotalSeconds / window.TotalSeconds);
        return current + (sample - current) * alpha;
    }
}
