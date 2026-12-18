namespace MillPulse.Core.Simulation;

/// <summary>
/// Room humidity and temperature of one section. The humidification plant holds humidity near its set point,
/// so readings wander slowly and are pulled back (a mean-reverting random walk). A drift moves the set point for a
/// while, as when a humidification plant fails or is set wrongly.
/// </summary>
public sealed class SectionClimate(double targetHumidityPct, Random rng)
{
    private const double Reversion = 0.02;

    private TimeSpan _driftLeft;

    /// <summary>The section's normal humidity set point.</summary>
    public double NormalHumidityPct { get; } = targetHumidityPct;
    public double TargetHumidityPct { get; private set; } = targetHumidityPct;
    public double HumidityPct { get; private set; } = targetHumidityPct;
    public double TemperatureC { get; private set; } = 31;
    public bool Drifting => _driftLeft > TimeSpan.Zero;

    public void Drift(double amountPct, TimeSpan duration)
    {
        TargetHumidityPct = NormalHumidityPct + amountPct;
        _driftLeft = duration;
    }

    public void EndDrift()
    {
        TargetHumidityPct = NormalHumidityPct;
        _driftLeft = TimeSpan.Zero;
    }

    /// <summary>Advances one tick (the simulator ticks once a second).</summary>
    public void Step(TimeSpan dt)
    {
        if (_driftLeft > TimeSpan.Zero)
        {
            _driftLeft -= dt;
            if (_driftLeft <= TimeSpan.Zero)
            {
                EndDrift();
            }
        }

        HumidityPct += (TargetHumidityPct - HumidityPct) * Reversion + (rng.NextDouble() - 0.5) * 0.3;
        TemperatureC += (31 - TemperatureC) * Reversion + (rng.NextDouble() - 0.5) * 0.1;
    }
}
