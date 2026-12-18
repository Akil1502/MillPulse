using System.Threading.Channels;
using Microsoft.Extensions.Options;
using MillPulse.Api.Scaling;
using MillPulse.Core.Downtime;
using MillPulse.Core.Floor;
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

    /// <summary>
    /// How long a new leader watches the floor before reconciling the stored open stops with what it has seen,
    /// so that it has heard from every machine at least once.
    /// </summary>
    public TimeSpan ReconcileAfter { get; init; } = TimeSpan.FromSeconds(5);
}

/// <summary>
/// Writes stop events to <c>downtime_events</c>. Readings are turned into start and end transitions by
/// <see cref="StopTracker"/> on the ingestion path; this service queues them and writes them in batches, so the
/// database never slows ingestion. A start inserts an open event, an end closes the machine's open event.
/// </summary>
public sealed partial class DowntimeRecorder(
    NpgsqlDataSource dataSource,
    StopTracker tracker,
    Leadership leadership,
    IOptions<DowntimeOptions> options,
    TimeProvider time,
    ILogger<DowntimeRecorder> logger) : BackgroundService
{
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)];

    private readonly Channel<StopTransition> _queue = Channel.CreateUnbounded<StopTransition>(
        new UnboundedChannelOptions { SingleReader = true });

    private readonly SemaphoreSlim _becameLeader = new(0);

    public void Post(StopTransition transition) => _queue.Writer.TryWrite(transition);

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        leadership.Changed += isLeader =>
        {
            if (isLeader)
            {
                _becameLeader.Release();
            }
        };
        if (leadership.IsLeader)
        {
            _becameLeader.Release();
        }

        return Task.WhenAll(WriteLoopAsync(stoppingToken), StaleLoopAsync(stoppingToken), ReconcileLoopAsync(stoppingToken));
    }

    private async Task StaleLoopAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5), time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            // Every instance keeps its tracker current; only the leader writes what it finds.
            var stale = tracker.CloseStale(time.GetUtcNow(), options.Value.StaleAfter);
            if (leadership.IsLeader)
            {
                foreach (var transition in stale)
                {
                    Post(transition);
                }
            }
        }
    }

    private async Task ReconcileLoopAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            await _becameLeader.WaitAsync(stoppingToken);
            await Task.Delay(options.Value.ReconcileAfter, time, stoppingToken);
            if (!leadership.IsLeader)
            {
                continue;
            }

            try
            {
                var plan = await ReconcileAsync(stoppingToken);
                if (!plan.IsEmpty)
                {
                    LogReconciled(logger, plan.Close.Count + plan.CloseAtLastReading.Count, plan.Start.Count);
                }
            }
            catch (NpgsqlException ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogReconcileFailed(logger, ex.Message);
            }
        }
    }

    /// <summary>
    /// Brings the stored open stops in line with this instance's stop tracker: run when this instance becomes the
    /// leader, after a restart or when taking over from another instance (see <see cref="StopReconciler"/>).
    /// </summary>
    internal async Task<ReconcilePlan> ReconcileAsync(CancellationToken cancellationToken)
    {
        var stored = new List<OpenStopEvent>();
        await using (var select = dataSource.CreateCommand(
            "SELECT id, machine_id, started_at, reported_code FROM downtime_events WHERE ended_at IS NULL"))
        await using (var reader = await select.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                stored.Add(new OpenStopEvent(
                    reader.GetInt64(0), reader.GetInt32(1), reader.GetFieldValue<DateTimeOffset>(2), (StopCode)reader.GetInt16(3)));
            }
        }

        var plan = StopReconciler.Plan(stored, tracker.Snapshot());
        if (plan.Close.Count > 0 || plan.CloseAtLastReading.Count > 0)
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await using var batch = new NpgsqlBatch(connection);
            foreach (var (id, at) in plan.Close)
            {
                var close = new NpgsqlBatchCommand("UPDATE downtime_events SET ended_at = $2 WHERE id = $1 AND ended_at IS NULL");
                close.Parameters.Add(new NpgsqlParameter<long> { TypedValue = id });
                close.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = at.ToUniversalTime() });
                batch.BatchCommands.Add(close);
            }

            if (plan.CloseAtLastReading.Count > 0)
            {
                var closeAtLast = new NpgsqlBatchCommand(CloseAtLastReadingSql);
                closeAtLast.Parameters.Add(new NpgsqlParameter<long[]> { TypedValue = [.. plan.CloseAtLastReading] });
                batch.BatchCommands.Add(closeAtLast);
            }

            await batch.ExecuteNonQueryAsync(cancellationToken);
        }

        await WriteAsync(plan.Start, cancellationToken);
        return plan;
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

    /// <summary>Ends a stop at the machine's last stored reading: for machines this instance has not heard from.</summary>
    private const string CloseAtLastReadingSql = """
        UPDATE downtime_events e
        SET ended_at = GREATEST(e.started_at, COALESCE(
            (SELECT max(t.ts) FROM telemetry t WHERE t.machine_id = e.machine_id AND t.ts >= e.started_at),
            e.started_at))
        WHERE e.ended_at IS NULL AND e.id = ANY($1)
        """;

    [LoggerMessage(Level = LogLevel.Information, Message = "Reconciled stored stops with the live floor: {Closed} closed, {Started} opened")]
    private static partial void LogReconciled(ILogger logger, int closed, int started);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not reconcile stored stops ({Reason}); trying again on the next change of leader")]
    private static partial void LogReconcileFailed(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not write {Count} downtime transitions; they were dropped")]
    private static partial void LogDropped(ILogger logger, int count, Exception exception);
}
