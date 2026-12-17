namespace MillPulse.Core.Telemetry;

public enum SimulatorCommandType
{
    PowerCut = 1,
    RestoreAll = 2,
}

/// <summary>A demo scenario sent to the simulator, for example a power cut in one section.</summary>
public sealed record SimulatorCommand(SimulatorCommandType Type, string? SectionCode = null, int DurationSeconds = 0);
