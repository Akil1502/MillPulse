namespace MillPulse.Core.Simulation;

/// <summary>
/// Room humidity and temperature of one section. The humidification plant holds humidity near its set point,
/// so readings wander slowly and are pulled back (a mean-reverting random walk).
/// </summary>
public sealed class SectionClimate(double targetHumidityPct, Random rng)
{
    private const double Reversion = 0.02;

    public double TargetHumidityPct { get; set; } = targetHumidityPct;
    public double HumidityPct { get; private set; } = targetHumidityPct;
    public double TemperatureC { get; private set; } = 31;

    public void Step()
    {
        HumidityPct += (TargetHumidityPct - HumidityPct) * Reversion + (rng.NextDouble() - 0.5) * 0.3;
        TemperatureC += (31 - TemperatureC) * Reversion + (rng.NextDouble() - 0.5) * 0.1;
    }
}
