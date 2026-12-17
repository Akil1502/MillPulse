using System.Threading.Channels;
using Microsoft.Extensions.Options;
using MillPulse.Core.Downtime;
using Npgsql;
using NpgsqlTypes;

namespace MillPulse.Api.Downtime;

public sealed class DowntimeOptions
{
    public const string Section = "Downtime";

    /// <summary>A machine with no readings for this long has its open stop closed at its last reading.</summary>
    public TimeSpan StaleAfter { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Breakdowns shorter than this are counted but operators are not asked for a reason.</summary>
    public TimeSpan ReasonRequiredAfter { get; init; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Writes stop events to <c>downtime_events</c>. Readings are turned into start and end transitions by
/// <see cref="StopTracker"/> on the ingestion path; this service queues them and writes them in batches, so the
/// database never slows ingestion. A start inserts an open event, an end closes the machine's open event.
/// </summary>
public sealed partial class DowntimeRecorder(
    NpgsqlDataSource dataSource,
    StopTracker tracker,
    IOptions<DowntimeOptions> options,
    TimeProvider time,
    ILogger<DowntimeRecorder> logger) : BackgroundService
{
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)];

    private readonly Channel<StopTransition> _queue = Channel.CreateUnbounded<StopTransition>(
        new UnboundedChannelOptions { SingleReader = true });

    public void Post(StopTransition transition) => _queue.Writer.TryWrite(transition);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(WriteLoopAsync(stoppingToken), StaleLoopAsync(stoppingToken));

    private async Task StaleLoopAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5), time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            foreach (var transition in tracker.CloseStale(time.GetUtcNow(), options.Value.StaleAfter))
            {
                Post(transition);
            }
        }
    }

    private async Task WriteLoopAsync(CancellationToken stoppingToken)
    {
        var reader = _queue.Reader;
        var batch = new List<StopTransition>();
        while (await reader.WaitToReadAsync(stoppingToken))
        {
            while (batch.Count < 500 && reader.TryRead(out var transition))
            {
                batch.Add(transition);
            }

            await WriteWithRetryAsync(batch, stoppingToken);
            batch.Clear();
        }
    }

    private async Task WriteWithRetryAsync(List<StopTransition> batch, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await WriteAsync(batch, cancellationToken);
                return;
            }
            catch (NpgsqlException ex) when (!cancellationToken.IsCancellationRequested)
            {
                if (attempt >= RetryDelays.Length)
                {
                    LogDropped(logger, batch.Count, ex);
                    return;
                }

                await Task.Delay(RetryDelays[attempt], time, cancellationToken);
            }
        }
    }

    /// <summary>Applies transitions in order, in one round trip.</summary>
    internal async Task WriteAsync(IReadOnlyList<StopTransition> transitions, CancellationToken cancellationToken)
    {
        if (transitions.Count == 0)
        {
            return;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var batch = new NpgsqlBatch(connection);
        foreach (var transition in transitions)
        {
            // Close the machine's open stop, if any. For a start this is a safety net: there should be none.
            var close = new NpgsqlBatchCommand(
                "UPDATE downtime_events SET ended_at = $2 WHERE machine_id = $1 AND ended_at IS NULL AND started_at <= $2");
            close.Parameters.Add(new NpgsqlParameter<int> { TypedValue = transition.MachineId });
            close.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = transition.At.ToUniversalTime() });
            batch.BatchCommands.Add(close);

            if (transition.Kind == StopTransitionKind.Started)
            {
                var open = new NpgsqlBatchCommand(
                    "INSERT INTO downtime_events (machine_id, started_at, state, reported_code) VALUES ($1, $2, $3, $4)");
                open.Parameters.Add(new NpgsqlParameter<int> { TypedValue = transition.MachineId });
                open.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = transition.At.ToUniversalTime() });
                open.Parameters.Add(new NpgsqlParameter { Value = (short)transition.State, NpgsqlDbType = NpgsqlDbType.Smallint });
                open.Parameters.Add(new NpgsqlParameter { Value = (short)transition.Code, NpgsqlDbType = NpgsqlDbType.Smallint });
                batch.BatchCommands.Add(open);
            }
        }

        await batch.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// After a restart, stops that were open when the API went down are closed at the machine's last stored
    /// reading. If the machine is still stopped, its next reading opens a new stop.
    /// </summary>
    public static async Task<int> CloseInterruptedAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE downtime_events e
            SET ended_at = GREATEST(e.started_at, COALESCE(
                (SELECT max(t.ts) FROM telemetry t WHERE t.machine_id = e.machine_id AND t.ts >= e.started_at),
                e.started_at))
            WHERE e.ended_at IS NULL
            """);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not write {Count} downtime transitions; they were dropped")]
    private static partial void LogDropped(ILogger logger, int count, Exception exception);
}
