namespace MillPulse.Core.Telemetry;

public enum SimulatorCommandType
{
    PowerCut = 1,
    /// <summary>Ends power cuts early and puts every section's humidity back to its set point.</summary>
    RestoreAll = 2,
    /// <summary>Starts a motor or bearing fault on one machine: it runs hotter and hotter until it trips.</summary>
    Overheat = 3,
    /// <summary>A fitter has fixed one machine: clears its fault and restarts it if the fault had tripped it.</summary>
    Repair = 4,
    /// <summary>Moves one section's humidity set point by <see cref="SimulatorCommand.Amount"/> for a while.</summary>
    HumidityDrift = 5,
}

/// <summary>A demo scenario sent to the simulator, for example a power cut in one section.</summary>
/// <param name="MachineId">The machine, for commands about one machine.</param>
/// <param name="Amount">The size of the change, for example the humidity drift in percentage points.</param>
public sealed record SimulatorCommand(
    SimulatorCommandType Type,
    string? SectionCode = null,
    int DurationSeconds = 0,
    int MachineId = 0,
    double Amount = 0);
