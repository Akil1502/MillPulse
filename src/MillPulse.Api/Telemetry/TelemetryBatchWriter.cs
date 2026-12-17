using System.Diagnostics;
using Microsoft.Extensions.Options;
using MillPulse.Api.Data;
using MillPulse.Core.Telemetry;
using Npgsql;
using NpgsqlTypes;

namespace MillPulse.Api.Telemetry;

/// <summary>
/// Drains the telemetry queue and writes readings to PostgreSQL in batches with binary COPY, which is roughly an
/// order of magnitude faster than row-by-row INSERTs. A failed batch is retried with back-off, then dropped and
/// counted, so a database outage never blocks the live floor.
/// </summary>
public sealed partial class TelemetryBatchWriter(
    TelemetryPipeline pipeline,
    NpgsqlDataSource dataSource,
    IOptions<IngestionOptions> options,
    TimeProvider time,
    ILogger<TelemetryBatchWriter> logger) : BackgroundService
{
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        var reader = pipeline.Reader;
        var batch = new List<TelemetryMessage>(settings.MaxBatchSize);

        try
        {
            while (await reader.WaitToReadAsync(stoppingToken))
            {
                // Let a batch build up unless one is already waiting.
                if (reader.Count < settings.MaxBatchSize)
                {
                    await Task.Delay(settings.FlushInterval, time, stoppingToken);
                }

                while (batch.Count < settings.MaxBatchSize && reader.TryRead(out var message))
                {
                    batch.Add(message);
                }

                await WriteWithRetryAsync(batch, stoppingToken);
                batch.Clear();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down: write what is already queued, within a short grace period.
            using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (reader.TryRead(out var message))
            {
                batch.Add(message);
            }

            if (batch.Count > 0)
            {
                await WriteWithRetryAsync(batch, grace.Token);
            }
        }
    }

    internal async Task WriteBatchAsync(IReadOnlyList<TelemetryMessage> batch, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var importer = await connection.BeginBinaryImportAsync(TelemetryTable.CopyCommand, cancellationToken);
        foreach (var m in batch)
        {
            await importer.StartRowAsync(cancellationToken);
            await importer.WriteAsync(m.MachineId, NpgsqlDbType.Integer, cancellationToken);
            await importer.WriteAsync(m.Timestamp.UtcDateTime, NpgsqlDbType.TimestampTz, cancellationToken);
            await importer.WriteAsync((short)m.State, NpgsqlDbType.Smallint, cancellationToken);
            await importer.WriteAsync((short)m.StopCode, NpgsqlDbType.Smallint, cancellationToken);
            await importer.WriteAsync((float)m.Speed, NpgsqlDbType.Real, cancellationToken);
            await importer.WriteAsync((float)m.OutputKg, NpgsqlDbType.Real, cancellationToken);
            await importer.WriteAsync((short)Math.Clamp(m.Breaks, 0, short.MaxValue), NpgsqlDbType.Smallint, cancellationToken);
            await importer.WriteAsync((float)m.TemperatureC, NpgsqlDbType.Real, cancellationToken);
            await importer.WriteAsync((float)m.HumidityPct, NpgsqlDbType.Real, cancellationToken);
            await importer.WriteAsync((float)m.WasteKg, NpgsqlDbType.Real, cancellationToken);
        }

        await importer.CompleteAsync(cancellationToken);
    }

    private async Task WriteWithRetryAsync(List<TelemetryMessage> batch, CancellationToken cancellationToken)
    {
        if (batch.Count == 0)
        {
            return;
        }

        using var activity = TelemetryPipeline.ActivitySource.StartActivity("telemetry.write_batch");
        activity?.SetTag("millpulse.batch.size", batch.Count);

        for (var attempt = 0; ; attempt++)
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                await WriteBatchAsync(batch, cancellationToken);
                pipeline.RecordBatch(batch.Count, Stopwatch.GetElapsedTime(started));
                return;
            }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException && !cancellationToken.IsCancellationRequested)
            {
                if (attempt >= RetryDelays.Length)
                {
                    pipeline.RecordDropped(batch.Count);
                    activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                    LogBatchDropped(ex, batch.Count);
                    return;
                }

                LogBatchRetry(batch.Count, attempt + 1, ex.Message);
                await Task.Delay(RetryDelays[attempt], time, cancellationToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Writing {Count} readings failed (attempt {Attempt}): {Reason}; retrying")]
    private partial void LogBatchRetry(int count, int attempt, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Dropped {Count} readings after repeated write failures")]
    private partial void LogBatchDropped(Exception exception, int count);
}
