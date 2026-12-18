using System.Globalization;
using System.Text.RegularExpressions;
using Npgsql;

namespace MillPulse.Api.Data;

/// <summary>
/// The raw telemetry table: one row per machine per second, about 18 million rows a day for the demo floor.
/// It is range-partitioned by UTC day, so old data is removed by dropping a whole partition (instant, no vacuum)
/// and a query for one day only reads that day's partition.
/// </summary>
public static partial class TelemetryTable
{
    public const string CopyCommand =
        "COPY telemetry (machine_id, ts, state, stop_code, speed, output_kg, breaks, temperature_c, humidity_pct, waste_kg) FROM STDIN (FORMAT BINARY)";

    /// <summary>The table as the initial migration created it. Later migrations add columns (waste_kg).</summary>
    public const string CreateSql = """
        CREATE TABLE telemetry (
            machine_id    integer     NOT NULL,
            ts            timestamptz NOT NULL,
            state         smallint    NOT NULL,
            stop_code     smallint    NOT NULL,
            speed         real        NOT NULL,
            output_kg     real        NOT NULL,
            breaks        smallint    NOT NULL,
            temperature_c real        NOT NULL,
            humidity_pct  real        NOT NULL
        ) PARTITION BY RANGE (ts);

        CREATE INDEX ix_telemetry_machine_ts ON telemetry (machine_id, ts);

        -- Catches readings outside every day partition (for example a gateway with a wrong clock), so they are
        -- kept rather than rejected.
        CREATE TABLE telemetry_default PARTITION OF telemetry DEFAULT;
        """;

    public const string DropSql = "DROP TABLE IF EXISTS telemetry;";

    /// <summary>Added for OEE quality. Existing rows get 0: no waste was measured before.</summary>
    public const string AddWasteSql = "ALTER TABLE telemetry ADD COLUMN waste_kg real NOT NULL DEFAULT 0;";

    public const string DropWasteSql = "ALTER TABLE telemetry DROP COLUMN IF EXISTS waste_kg;";

    /// <summary>
    /// Makes storing a reading idempotent: one row per machine per second, so a reading written twice (by a leader
    /// that was cut off and the one that took over, or by a new leader re-writing the last seconds) is kept once.
    /// Removes any duplicates first.
    /// </summary>
    public const string UniqueReadingsSql = """
        DELETE FROM telemetry t USING (
            SELECT machine_id, ts, min(ctid) AS keep FROM telemetry GROUP BY machine_id, ts HAVING count(*) > 1
        ) d
        WHERE t.machine_id = d.machine_id AND t.ts = d.ts AND t.ctid <> d.keep;

        DROP INDEX IF EXISTS ix_telemetry_machine_ts;
        CREATE UNIQUE INDEX ux_telemetry_machine_ts ON telemetry (machine_id, ts);
        """;

    public const string NonUniqueReadingsSql = """
        DROP INDEX IF EXISTS ux_telemetry_machine_ts;
        CREATE INDEX ix_telemetry_machine_ts ON telemetry (machine_id, ts);
        """;

    private const string Columns = "machine_id, ts, state, stop_code, speed, output_kg, breaks, temperature_c, humidity_pct, waste_kg";

    /// <summary>A session-local table each batch is copied into first; emptied when the transaction commits.</summary>
    public const string CreateStagingSql =
        "CREATE TEMP TABLE IF NOT EXISTS telemetry_staging (LIKE telemetry INCLUDING DEFAULTS) ON COMMIT DELETE ROWS";

    public const string CopyToStagingCommand = $"COPY telemetry_staging ({Columns}) FROM STDIN (FORMAT BINARY)";

    /// <summary>Moves a staged batch into telemetry, skipping readings already stored. Returns the rows added.</summary>
    public const string InsertFromStagingSql =
        $"INSERT INTO telemetry ({Columns}) SELECT {Columns} FROM telemetry_staging ON CONFLICT (machine_id, ts) DO NOTHING";

    public static string PartitionName(DateOnly day) =>
        string.Create(CultureInfo.InvariantCulture, $"telemetry_p{day:yyyyMMdd}");

    public static string CreatePartitionSql(DateOnly day) => string.Create(
        CultureInfo.InvariantCulture,
        $"CREATE TABLE IF NOT EXISTS {PartitionName(day)} PARTITION OF telemetry FOR VALUES FROM ('{day:yyyy-MM-dd} 00:00:00+00') TO ('{day.AddDays(1):yyyy-MM-dd} 00:00:00+00')");

    public static bool TryParsePartitionDay(string tableName, out DateOnly day)
    {
        day = default;
        var match = PartitionNamePattern().Match(tableName);
        return match.Success
            && DateOnly.TryParseExact(match.Groups[1].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
    }

    /// <summary>
    /// Creates day partitions from yesterday to two days ahead and drops partitions older than the retention period.
    /// Safe to run any number of times.
    /// </summary>
    public static async Task<(int Created, IReadOnlyList<string> Dropped)> MaintainPartitionsAsync(
        NpgsqlDataSource dataSource, DateOnly today, int retentionDays, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        var existing = new List<string>();
        await using (var list = new NpgsqlCommand(
            """
            SELECT child.relname
            FROM pg_inherits
            JOIN pg_class parent ON parent.oid = pg_inherits.inhparent
            JOIN pg_class child ON child.oid = pg_inherits.inhrelid
            WHERE parent.relname = 'telemetry'
            """, connection))
        await using (var reader = await list.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                existing.Add(reader.GetString(0));
            }
        }

        var created = 0;
        for (var day = today.AddDays(-1); day <= today.AddDays(2); day = day.AddDays(1))
        {
            if (existing.Contains(PartitionName(day)))
            {
                continue;
            }

            await using var create = new NpgsqlCommand(CreatePartitionSql(day), connection);
            await create.ExecuteNonQueryAsync(cancellationToken);
            created++;
        }

        var dropped = new List<string>();
        var oldestKept = today.AddDays(-retentionDays);
        foreach (var name in existing)
        {
            if (TryParsePartitionDay(name, out var day) && day < oldestKept)
            {
                // The name comes from the catalog and matched the strict pattern above, so it is safe to inline.
                await using var drop = new NpgsqlCommand($"DROP TABLE IF EXISTS {name}", connection);
                await drop.ExecuteNonQueryAsync(cancellationToken);
                dropped.Add(name);
            }
        }

        return (created, dropped);
    }

    [GeneratedRegex("^telemetry_p([0-9]{8})$")]
    private static partial Regex PartitionNamePattern();
}
