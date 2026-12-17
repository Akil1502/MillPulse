using System.Text.Json;
using MillPulse.Core.Floor;
using MillPulse.Core.Telemetry;

namespace MillPulse.Core.Tests;

public sealed class TelemetryJsonTests
{
    [Fact]
    public void Telemetry_round_trips_with_camel_case_names_and_enum_strings()
    {
        var message = new TelemetryMessage(7, new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero),
            MachineState.Stopped, StopCode.PowerFailure, 0, 0, 0, 38.5, 55.2);

        var json = JsonSerializer.Serialize(message, MillPulseJsonContext.Default.TelemetryMessage);
        var back = JsonSerializer.Deserialize(json, MillPulseJsonContext.Default.TelemetryMessage);

        Assert.Contains("\"machineId\":7", json, StringComparison.Ordinal);
        Assert.Contains("\"state\":\"stopped\"", json, StringComparison.Ordinal);
        Assert.Contains("\"stopCode\":\"powerFailure\"", json, StringComparison.Ordinal);
        Assert.Equal(message, back);
    }
}
