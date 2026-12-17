using MillPulse.Core.Telemetry;

namespace MillPulse.Api.Telemetry;

public interface ISimulatorCommandSender
{
    /// <summary>Sends a demo scenario to the simulator. Returns false if the broker is not connected.</summary>
    Task<bool> SendAsync(SimulatorCommand command, CancellationToken cancellationToken);
}
