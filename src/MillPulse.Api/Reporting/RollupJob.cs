using Microsoft.Extensions.Options;
using MillPulse.Core.Floor;
using MillPulse.Core.Shifts;
using Npgsql;

namespace MillPulse.Api.Reporting;

public sealed class RollupOptions
{
    public const string Section = "Rollup";

    public bool Enabled { get; init; } = true;

    /// <summary>How often the job runs.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>A minute is rolled up only once it is this far in the past, so its readings have arrived.</summary>
    public TimeSpan Lateness { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Minutes before the watermark that are recomputed on every run, to pick up readings that came late.</summary>
    public TimeSpan Overlap { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>How far back the first run starts. Raw telemetry is not kept longer than this anyway.</summary>
    public TimeSpan CatchUp { get; init; } = TimeSpan.FromDays(3);

    public TimeSpan MinuteRetention { get; init; } = TimeSpan.FromDays(14);
}

/// <summary>What one run of the rollup job covered.</summary>
public sealed record RollupRun(DateTimeOffset From, DateTimeOffset To, int MinuteRows, IReadOnlyList<ShiftWindow> Shifts);

/// <summary>
/// Turns raw telemetry into per-minute counters, and per-minute counters into per-shift counters, with SQL. Every
/// step recomputes whole buckets from their source and upserts them, so running it twice, or over a range already
/// done, gives the same result. A watermark records how far it has got.
/// </summary>
public sealed partial class RollupJob(
    NpgsqlDataSource dataSource,
    ShiftCalendar shifts,
    TimeProvider time,
    IOptions<RollupOptions> options,
    ILogger<RollupJob> logger)
{
    public const string MinutesWatermark = "minutes";

    private static readonly TimeSpan Chunk = TimeSpan.FromHours(1);

    // The machines report once a second, so a count of readings is a number of seconds.
    private const string MinutesSql = """
        INSERT INTO machine_minutes AS m
            (bucket, machine_id, reported_seconds, run_seconds, planned_stop_seconds, breakdown_seconds,
             output_kg, waste_kg, breaks, max_temperature_c, humidity_pct)
        SELECT date_bin('1 minute', ts, TIMESTAMPTZ '2000-01-01 00:00:00+00'),
               machine_id,
               count(*),
               count(*) FILTER (WHERE state = $3),
               count(*) FILTER (WHERE state = $4),
               count(*) FILTER (WHERE state = $5),
               sum(output_kg),
               sum(waste_kg),
               sum(breaks),
               max(temperature_c),
               avg(humidity_pct)
        FROM telemetry
        WHERE ts >= $1 AND ts < $2
        GROUP BY 1, 2
        ON CONFLICT (bucket, machine_id) DO UPDATE SET
            reported_seconds = excluded.reported_seconds,
            run_seconds = excluded.run_seconds,
            planned_stop_seconds = excluded.planned_stop_seconds,
            breakdown_seconds = excluded.breakdown_seconds,
            output_kg = excluded.output_kg,
            waste_kg = excluded.waste_kg,
            breaks = excluded.breaks,
            max_temperature_c = excluded.max_temperature_c,
            humidity_pct = excluded.humidity_pct
        """;

    private const string ShiftSql = """
        INSERT INTO machine_shifts AS s
            (shift_start, machine_id, shift_end, production_date, shift_name, reported_seconds, run_seconds,
             planned_stop_seconds, breakdown_seconds, output_kg, waste_kg, breaks, updated_at)
        SELECT $1, machine_id, $2, $3, $4,
               sum(reported_seconds), sum(run_seconds), sum(planned_stop_seconds), sum(breakdown_seconds),
               sum(output_kg), sum(waste_kg), sum(breaks), $5
        FROM machine_minutes
        WHERE bucket >= $1 AND bucket < $2
        GROUP BY machine_id
        ON CONFLICT (shift_start, machine_id) DO UPDATE SET
            reported_seconds = excluded.reported_seconds,
            run_seconds = excluded.run_seconds,
            planned_stop_seconds = excluded.planned_stop_seconds,
            breakdown_seconds = excluded.breakdown_seconds,
            output_kg = excluded.output_kg,
            waste_kg = excluded.waste_kg,
            breaks = excluded.breaks,
            updated_at = excluded.updated_at
        """;

    /// <summary>Rolls up everything from the watermark (less the overlap) to the last complete minute.</summary>
    public async Task<RollupRun?> RunOnceAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var now = time.GetUtcNow();
        var to = FloorToMinute(now - settings.Lateness);
        var earliest = FloorToMinute(now - settings.CatchUp);
        var watermark = await ReadWatermarkAsync(cancellationToken);
        var from = watermark is { } w ? Max(earliest, FloorToMinute(w - settings.Overlap)) : earliest;
        if (from >= to)
        {
            return null;
        }

        var rows = 0;
        for (var chunkStart = from; chunkStart < to; chunkStart += Chunk)
        {
            rows += await RollUpMinutesAsync(chunkStart, Min(chunkStart + Chunk, to), cancellationToken);
        }

        var touched = new List<ShiftWindow>();
        for (var shift = shifts.ShiftAt(from); shift.Start < to; shift = shifts.ShiftAt(shift.End))
        {
            await RollUpShiftAsync(shift, cancellationToken);
            touched.Add(shift);
        }

        await WriteWatermarkAsync(to, cancellationToken);
        LogRolledUp(logger, from, to, rows, touched.Count);
        return new RollupRun(from, to, rows, touched);
    }

    /// <summary>Recomputes the minute buckets in [from, to) from raw telemetry. Returns the rows written.</summary>
    public async Task<int> RollUpMinutesAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(MinutesSql);
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = from.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = to.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = (short)MachineState.Running });
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = (short)MachineState.Idle });
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = (short)MachineState.Stopped });
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Recomputes one shift's per-machine counters from the minute buckets.</summary>
    public async Task<int> RollUpShiftAsync(ShiftWindow shift, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(ShiftSql);
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = shift.Start.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = shift.End.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter<DateOnly> { TypedValue = shifts.ProductionDate(shift) });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = shift.Name });
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = time.GetUtcNow().ToUniversalTime() });
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Deletes minute buckets older than the retention period. Shift rows are kept.</summary>
    public async Task<int> PurgeMinutesAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("DELETE FROM machine_minutes WHERE bucket < $1");
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = (time.GetUtcNow() - options.Value.MinuteRetention).ToUniversalTime() });
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<DateTimeOffset?> ReadWatermarkAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT watermark FROM job_watermarks WHERE name = $1");
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = MinutesWatermark });
        return await command.ExecuteScalarAsync(cancellationToken) is DateTime value
            ? new DateTimeOffset(value, TimeSpan.Zero)
            : null;
    }

    private async Task WriteWatermarkAsync(DateTimeOffset watermark, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO job_watermarks (name, watermark) VALUES ($1, $2)
            ON CONFLICT (name) DO UPDATE SET watermark = excluded.watermark
            """);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = MinutesWatermark });
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = watermark.ToUniversalTime() });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    internal static DateTimeOffset FloorToMinute(DateTimeOffset instant)
    {
        var utc = instant.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - utc.Ticks % TimeSpan.TicksPerMinute, TimeSpan.Zero);
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    [LoggerMessage(Level = LogLevel.Debug, Message = "Rolled up {From:u} to {To:u}: {Rows} minute rows, {Shifts} shifts")]
    private static partial void LogRolledUp(ILogger logger, DateTimeOffset from, DateTimeOffset to, int rows, int shifts);
}
