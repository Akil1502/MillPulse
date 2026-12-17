namespace MillPulse.Api.Telemetry;

public sealed class IngestionOptions
{
    public const string Section = "Ingestion";

    /// <summary>Readings waiting to be written. If the database falls this far behind, new readings are dropped (and counted).</summary>
    public int QueueCapacity { get; set; } = 100_000;

    public int MaxBatchSize { get; set; } = 5_000;

    /// <summary>How long the writer lets readings accumulate before writing a batch.</summary>
    public TimeSpan FlushInterval { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Days of raw telemetry to keep. Older day partitions are dropped.</summary>
    public int RetentionDays { get; set; } = 3;
}
