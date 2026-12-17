namespace MillPulse.Core.Telemetry;

/// <summary>Where the MQTT broker is. Bound from the "Mqtt" configuration section.</summary>
public sealed class MqttOptions
{
    public const string Section = "Mqtt";

    public bool Enabled { get; set; } = true;
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 1883;
}
