namespace MillPulse.Api.Floor;

public sealed class RealtimeOptions
{
    public const string Section = "Realtime";

    /// <summary>How often changes are pushed to browsers. Telemetry arrives far more often; this batches it.</summary>
    public TimeSpan BroadcastInterval { get; set; } = TimeSpan.FromMilliseconds(500);
}
