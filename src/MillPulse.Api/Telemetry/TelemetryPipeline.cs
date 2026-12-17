using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Threading.Channels;
using Microsoft.Extensions.Options;
using MillPulse.Core.Telemetry;

namespace MillPulse.Api.Telemetry;

/// <summary>
/// The in-memory queue between the MQTT listener and the database writer, and the ingestion metrics shown in the
/// Aspire dashboard. The MQTT callback must never wait on the database, so the queue is bounded and drops (and
/// counts) readings if the writer falls too far behind.
/// </summary>
public sealed class TelemetryPipeline
{
    public const string MeterName = "MillPulse.Ingestion";
    public static readonly ActivitySource ActivitySource = new(MeterName);

    private readonly Channel<TelemetryMessage> _channel;
    private readonly Counter<long> _received;
    private readonly Counter<long> _rejected;
    private readonly Counter<long> _dropped;
    private readonly Counter<long> _written;
    private readonly Histogram<int> _batchSize;
    private readonly Histogram<double> _batchDuration;

    public TelemetryPipeline(IOptions<IngestionOptions> options, IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        _received = meter.CreateCounter<long>("millpulse.telemetry.received", description: "Readings received from MQTT");
        _rejected = meter.CreateCounter<long>("millpulse.telemetry.rejected", description: "Readings rejected (malformed or unknown machine)");
        _dropped = meter.CreateCounter<long>("millpulse.telemetry.dropped", description: "Readings dropped because the writer fell behind or the database was down");
        _written = meter.CreateCounter<long>("millpulse.telemetry.written", description: "Readings written to PostgreSQL");
        _batchSize = meter.CreateHistogram<int>("millpulse.telemetry.batch.size", description: "Readings per COPY batch");
        _batchDuration = meter.CreateHistogram<double>("millpulse.telemetry.batch.duration", unit: "ms", description: "Time to write one batch");

        _channel = Channel.CreateBounded<TelemetryMessage>(
            new BoundedChannelOptions(options.Value.QueueCapacity)
            {
                FullMode = BoundedChannelFullMode.DropWrite,
                SingleReader = true,
                SingleWriter = false,
            },
            _ => _dropped.Add(1));

        meter.CreateObservableGauge("millpulse.telemetry.queue.depth", () => _channel.Reader.Count,
            description: "Readings waiting to be written");
    }

    public ChannelReader<TelemetryMessage> Reader => _channel.Reader;

    public void Enqueue(TelemetryMessage message)
    {
        _received.Add(1);
        _channel.Writer.TryWrite(message);
    }

    public void RecordRejected(string reason) => _rejected.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public void RecordDropped(int count) => _dropped.Add(count);

    public void RecordBatch(int size, TimeSpan duration)
    {
        _written.Add(size);
        _batchSize.Record(size);
        _batchDuration.Record(duration.TotalMilliseconds);
    }

    /// <summary>Stops accepting readings; the writer drains what is left and exits.</summary>
    public void Complete() => _channel.Writer.TryComplete();
}
