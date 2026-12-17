using MillPulse.Core.Floor;

namespace MillPulse.Core.Telemetry;

/// <summary>
/// One reading from one machine, as its controller publishes it once a second over MQTT.
/// <see cref="OutputKg"/> and <see cref="Breaks"/> are counts since the previous reading, not running totals,
/// so a lost message loses one second of production rather than corrupting a counter.
/// <see cref="WasteKg"/> is the part of <see cref="OutputKg"/> that became waste. It is last, with a default, so
/// readings from controllers that do not report waste still parse.
/// </summary>
public sealed record TelemetryMessage(
    int MachineId,
    DateTimeOffset Timestamp,
    MachineState State,
    StopCode StopCode,
    double Speed,
    double OutputKg,
    int Breaks,
    double TemperatureC,
    double HumidityPct,
    double WasteKg = 0);
