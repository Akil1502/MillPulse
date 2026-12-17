using System.Text.Json;
using System.Text.Json.Serialization;
using MillPulse.Core.Floor;

namespace MillPulse.Core.Telemetry;

/// <summary>Writes enum values as camelCase strings ("running", "powerFailure").</summary>
public sealed class CamelCaseEnumConverter<TEnum>() : JsonStringEnumConverter<TEnum>(JsonNamingPolicy.CamelCase)
    where TEnum : struct, Enum;

/// <summary>Source-generated JSON for the MQTT wire format: no reflection on the hot path.</summary>
[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    Converters =
    [
        typeof(CamelCaseEnumConverter<MachineState>),
        typeof(CamelCaseEnumConverter<StopCode>),
        typeof(CamelCaseEnumConverter<SimulatorCommandType>),
    ])]
[JsonSerializable(typeof(TelemetryMessage))]
[JsonSerializable(typeof(SimulatorCommand))]
public sealed partial class MillPulseJsonContext : JsonSerializerContext;
