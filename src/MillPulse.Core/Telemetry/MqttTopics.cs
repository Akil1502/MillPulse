namespace MillPulse.Core.Telemetry;

public static class MqttTopics
{
    /// <summary>Matches every machine's telemetry topic.</summary>
    public const string AllTelemetry = "millpulse/telemetry/#";

    public const string SimulatorCommands = "millpulse/commands/simulator";

    public static string Telemetry(string sectionCode, string machineCode) =>
        $"millpulse/telemetry/{sectionCode}/{machineCode}";
}
