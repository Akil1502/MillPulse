using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MillPulse.Api.Plant;
using MillPulse.Api.Users;
using MillPulse.Api.Telemetry;
using MillPulse.Core.Alerts;
using MillPulse.Core.Floor;
using MillPulse.Core.Live;
using MillPulse.Core.Shifts;
using Npgsql;

namespace MillPulse.Api.Data;

/// <summary>
/// Runs once at startup, before any background service: applies migrations, seeds the demo floor into an empty
/// database, makes sure today's telemetry partitions exist, loads the machines into the live floor state and
/// restores the current shift's production from stored telemetry. Instances starting together take turns, under an
/// advisory lock, so only the first migrates and seeds.
/// </summary>
public static partial class DatabaseInitializer
{
    public static async Task InitializeDatabaseAsync(this WebApplication app, CancellationToken cancellationToken = default)
    {
        var services = app.Services;
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DatabaseInitializer).FullName!);
        var time = services.GetRequiredService<TimeProvider>();

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MillDbContext>();
        var dataSource = services.GetRequiredService<NpgsqlDataSource>();

        // The lock lives in the "postgres" database, which exists before ours does, so the first instance can
        // create and migrate the database while the others wait.
        // The data source hides the password, so build the connection from the configured string instead.
        var configured = services.GetRequiredService<IConfiguration>().GetConnectionString("millpulse");
        var maintenance = new NpgsqlConnectionStringBuilder(configured) { Database = "postgres", Pooling = false };
        await using (var initLock = await OpenWithRetryAsync(maintenance.ConnectionString, logger, cancellationToken))
        {
            await using (var take = new NpgsqlCommand("SELECT pg_advisory_lock(hashtext('millpulse:init'))", initLock))
            {
                await take.ExecuteNonQueryAsync(cancellationToken);
            }

            await MigrateWithRetryAsync(db, logger, cancellationToken);
            var scale = services.GetRequiredService<IOptions<PlantOptions>>().Value.Scale;
            await SeedFloorAsync(db, scale, logger, cancellationToken);
            var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
            var retentionDays = services.GetRequiredService<IOptions<IngestionOptions>>().Value.RetentionDays;
            await TelemetryTable.MaintainPartitionsAsync(dataSource, today, retentionDays, cancellationToken);
            EnsureCookieKey(services, time.GetUtcNow());
            await UserSeeder.SeedAsync(scope.ServiceProvider, logger, cancellationToken);
            // Closing the connection releases the lock.
        }

        // Stops left open by a previous run are reconciled by whichever instance becomes the leader.

        var machines = await db.Machines
            .AsNoTracking()
            .Select(m => new MachineInfo(m.Id, m.Code, m.Section.Code, m.Kind, m.RatedSpeed, m.RatedOutputKgPerHour))
            .ToListAsync(cancellationToken);
        var floor = services.GetRequiredService<LiveFloorState>();
        floor.Load(machines);
        services.GetRequiredService<AlertEngine>().Load(machines);

        var shift = services.GetRequiredService<ShiftCalendar>().ShiftAt(time.GetUtcNow());
        var shiftYarnKg = await YarnSpunSinceAsync(dataSource, shift, cancellationToken);
        floor.SeedShiftOutput(shift, shiftYarnKg);
        LogReady(logger, machines.Count, shift.Name, shiftYarnKg);
    }

    /// <summary>
    /// Makes sure a key for protecting sign-in cookies exists before any instance needs one. Created here, under the
    /// start-up lock, instances starting together cannot each make their own and reject each other's cookies.
    /// </summary>
    private static void EnsureCookieKey(IServiceProvider services, DateTimeOffset now)
    {
        var keys = services.GetRequiredService<IKeyManager>();
        if (!keys.GetAllKeys().Any(k => !k.IsRevoked && k.ActivationDate <= now && k.ExpirationDate > now.AddDays(7)))
        {
            keys.CreateNewKey(now, now.AddDays(90));
        }
    }

    private static async Task<NpgsqlConnection> OpenWithRetryAsync(string connectionString, ILogger logger, CancellationToken cancellationToken)
    {
        // The database server may still be starting (a fresh container or the local dev server).
        for (var attempt = 1; ; attempt++)
        {
            var connection = new NpgsqlConnection(connectionString);
            try
            {
                await connection.OpenAsync(cancellationToken);
                return connection;
            }
            catch (NpgsqlException ex) when (attempt < 30 && ex.IsTransient)
            {
                await connection.DisposeAsync();
                LogWaitingForDatabase(logger, attempt, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
        }
    }

    private static async Task MigrateWithRetryAsync(MillDbContext db, ILogger logger, CancellationToken cancellationToken)
    {
        // The database may still be starting (a fresh container or the local dev server).
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await db.Database.MigrateAsync(cancellationToken);
                return;
            }
            catch (NpgsqlException ex) when (attempt < 30 && ex.IsTransient)
            {
                LogWaitingForDatabase(logger, attempt, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
        }
    }

    private static async Task SeedFloorAsync(MillDbContext db, int scale, ILogger logger, CancellationToken cancellationToken)
    {
        if (await db.Sections.AnyAsync(cancellationToken))
        {
            return;
        }

        var order = 0;
        foreach (var blueprint in FloorBlueprint.Scaled(Math.Max(1, scale)))
        {
            var profile = MachineProfile.For(blueprint.Kind);
            var section = new Section
            {
                Code = blueprint.Code,
                Name = blueprint.Name,
                Kind = blueprint.Kind,
                Columns = blueprint.Columns,
                DisplayOrder = ++order,
            };
            section.Machines.AddRange(FloorBlueprint.MachinesOf(blueprint).Select(m => new Machine
            {
                Code = m.Code,
                Kind = m.Kind,
                Position = m.Position,
                RatedSpeed = profile.RatedSpeed,
                RatedOutputKgPerHour = profile.RatedOutputKgPerHour,
            }));
            db.Sections.Add(section);
        }

        await db.SaveChangesAsync(cancellationToken);
        LogSeeded(logger, FloorBlueprint.Sections.Sum(s => s.MachineCount));
    }

    private static async Task<double> YarnSpunSinceAsync(NpgsqlDataSource dataSource, ShiftWindow shift, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT COALESCE(SUM(t.output_kg::double precision), 0)
            FROM telemetry t
            JOIN machines m ON m.id = t.machine_id
            WHERE m.kind = @kind AND t.ts >= @start AND t.ts < @end
            """);
        command.Parameters.AddWithValue("kind", nameof(MachineKind.RingFrame));
        command.Parameters.AddWithValue("start", shift.Start.UtcDateTime);
        command.Parameters.AddWithValue("end", shift.End.UtcDateTime);
        return (double)(await command.ExecuteScalarAsync(cancellationToken) ?? 0d);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Database not ready (attempt {Attempt}): {Reason}")]
    private static partial void LogWaitingForDatabase(ILogger logger, int attempt, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Seeded the demo floor with {Count} machines")]
    private static partial void LogSeeded(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Live floor ready: {Count} machines; shift {Shift} has {YarnKg:F1} kg spun so far")]
    private static partial void LogReady(ILogger logger, int count, string shift, double yarnKg);
}
