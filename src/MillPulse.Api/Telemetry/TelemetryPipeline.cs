using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Threading.Channels;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;
using MillPulse.Api.Scaling;
using MillPulse.Core.Telemetry;

namespace MillPulse.Api.Telemetry;

/// <summary>
/// The in-memory queue between the MQTT listener and the database writer, and the ingestion metrics shown in the
/// Aspire dashboard. The MQTT callback must never wait on the database, so the queue is bounded and drops (and
/// counts) readings if the writer falls too far behind.
/// </summary>
public sealed class TelemetryPipeline : ILeaderBuffer
{
    public const string MeterName = "MillPulse.Ingestion";

    /// <summary>How far back a new leader re-writes: longer than a takeover takes, so nothing falls between leaders.</summary>
    public static readonly TimeSpan RecentWindow = TimeSpan.FromSeconds(15);

    private readonly ConcurrentQueue<TelemetryMessage> _recent = new();
    public static readonly ActivitySource ActivitySource = new(MeterName);

    private readonly Channel<TelemetryMessage> _channel;
    private readonly Counter<long> _received;
    private readonly Counter<long> _rejected;
    private readonly Counter<long> _dropped;
    private readonly Counter<long> _written;
    private readonly Counter<long> _duplicates;
    private readonly Histogram<int> _batchSize;
    private readonly Histogram<double> _batchDuration;
    private long _receivedTotal;
    private long _writtenTotal;
    private long _droppedTotal;
    private long _notStoredTotal;
    private long _duplicatesTotal;

    public TelemetryPipeline(IOptions<IngestionOptions> options, IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        _received = meter.CreateCounter<long>("millpulse.telemetry.received", description: "Readings received from MQTT");
        _rejected = meter.CreateCounter<long>("millpulse.telemetry.rejected", description: "Readings rejected (malformed or unknown machine)");
        _dropped = meter.CreateCounter<long>("millpulse.telemetry.dropped", description: "Readings dropped because the writer fell behind or the database was down");
        _written = meter.CreateCounter<long>("millpulse.telemetry.written", description: "Readings written to PostgreSQL");
        _duplicates = meter.CreateCounter<long>("millpulse.telemetry.duplicates", description: "Readings skipped because they were stored already");
        _batchSize = meter.CreateHistogram<int>("millpulse.telemetry.batch.size", description: "Readings per COPY batch");
        _batchDuration = meter.CreateHistogram<double>("millpulse.telemetry.batch.duration", unit: "ms", description: "Time to write one batch");

        _channel = Channel.CreateBounded<TelemetryMessage>(
            new BoundedChannelOptions(options.Value.QueueCapacity)
            {
                FullMode = BoundedChannelFullMode.DropWrite,
                SingleReader = true,
                SingleWriter = false,
            },
            _ =>
            {
                _dropped.Add(1);
                Interlocked.Increment(ref _droppedTotal);
            });

        meter.CreateObservableGauge("millpulse.telemetry.queue.depth", () => _channel.Reader.Count,
            description: "Readings waiting to be written");
    }

    public ChannelReader<TelemetryMessage> Reader => _channel.Reader;

    /// <summary>Running totals since this instance started, for the diagnostics endpoint.</summary>
    public IngestionTotals Totals => new(
        Interlocked.Read(ref _receivedTotal),
        Interlocked.Read(ref _writtenTotal),
        Interlocked.Read(ref _droppedTotal),
        Interlocked.Read(ref _notStoredTotal),
        Interlocked.Read(ref _duplicatesTotal),
        _channel.Reader.Count);

    public void Enqueue(TelemetryMessage message)
    {
        _received.Add(1);
        Interlocked.Increment(ref _receivedTotal);
        _channel.Writer.TryWrite(message);
    }

    /// <summary>A reading this instance used for its live view but did not store, because it is not the leader.</summary>
    public void RecordNotStored()
    {
        Interlocked.Increment(ref _receivedTotal);
        Interlocked.Increment(ref _notStoredTotal);
    }

    public void RecordRejected(string reason) => _rejected.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public void RecordDropped(int count)
    {
        _dropped.Add(count);
        Interlocked.Add(ref _droppedTotal, count);
    }

    /// <param name="written">Readings added; the rest of the batch was stored already.</param>
    public void RecordBatch(int size, int written, TimeSpan duration)
    {
        _written.Add(written);
        Interlocked.Add(ref _writtenTotal, written);
        _duplicates.Add(size - written);
        Interlocked.Add(ref _duplicatesTotal, size - written);
        _batchSize.Record(size);
        _batchDuration.Record(duration.TotalMilliseconds);
    }

    /// <summary>
    /// Keeps every reading this instance applied, for <see cref="RecentWindow"/>, leader or not, so that an instance
    /// that takes over can re-write what the previous leader may not have stored.
    /// </summary>
    public void Remember(TelemetryMessage message)
    {
        _recent.Enqueue(message);
        var cutoff = message.Timestamp - RecentWindow;
        while (_recent.TryPeek(out var oldest) && oldest.Timestamp < cutoff)
        {
            _recent.TryDequeue(out _);
        }
    }

    public int RequeueRecent()
    {
        var requeued = 0;
        foreach (var message in _recent.ToArray())
        {
            _channel.Writer.TryWrite(message);
            requeued++;
        }

        return requeued;
    }

    /// <summary>Stops accepting readings; the writer drains what is left and exits.</summary>
    public void Complete() => _channel.Writer.TryComplete();
}

/// <param name="NotStored">Readings used only for this instance's live view, because another instance is the leader.</param>
/// <param name="Duplicates">Readings skipped because they were stored already (by this or another instance).</param>
public sealed record IngestionTotals(long Received, long Written, long Dropped, long NotStored, long Duplicates, int QueueDepth);
