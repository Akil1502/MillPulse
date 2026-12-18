namespace MillPulse.Simulator;

public sealed class SimulatorOptions
{
    public const string Section = "Simulator";

    /// <summary>How often every machine publishes a reading.</summary>
    public TimeSpan TickInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Seed for all randomness. The same seed gives the same sequence of stops.</summary>
    public int Seed { get; set; } = 2026;

    /// <summary>The key the API expects from the machine gateway (its Gateway:Key), sent as X-Gateway-Key.</summary>
    public string? GatewayKey { get; set; }
}
