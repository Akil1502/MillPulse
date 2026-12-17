using MillPulse.Core.Telemetry;

namespace MillPulse.Api.Telemetry;

/// <summary>Used when MQTT is switched off (Mqtt:Enabled = false), for example in tests.</summary>
internal sealed class DisabledCommandSender : ISimulatorCommandSender
{
    public Task<bool> SendAsync(SimulatorCommand command, CancellationToken cancellationToken) => Task.FromResult(false);
}
