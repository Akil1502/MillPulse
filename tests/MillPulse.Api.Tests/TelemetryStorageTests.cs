using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MillPulse.Api.Data;
using MillPulse.Api.Telemetry;
using MillPulse.Core.Floor;
using MillPulse.Core.Telemetry;
using Npgsql;

namespace MillPulse.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class TelemetryStorageTests(ApiFactory factory)
{
    private NpgsqlDataSource DataSource => factory.Services.GetRequiredService<NpgsqlDataSource>();

    [Fact]
    public async Task Readings_are_bulk_copied_into_the_telemetry_table()
    {
        var writer = factory.Services.GetServices<IHostedService>().OfType<TelemetryBatchWriter>().Single();
        // A unique second in the current day, so the rows land in a real day partition and do not clash with other runs.
        var at = DateTimeOffset.UtcNow.AddTicks(-(DateTimeOffset.UtcNow.Ticks % TimeSpan.TicksPerSecond)).AddMilliseconds(Random.Shared.Next(1, 999));
        var batch = Enumerable.Range(0, 3)
            .Select(i => new TelemetryMessage(1, at.AddMicroseconds(i), MachineState.Running, StopCode.None, 18_500.5, 0.0072, 1, 44.2, 55.1))
            .ToList();

        await writer.WriteBatchAsync(batch, TestContext.Current.CancellationToken);

        await using var command = DataSource.CreateCommand(
            "SELECT count(*), max(state), sum(breaks) FROM telemetry WHERE machine_id = 1 AND ts >= $1 AND ts < $2");
        command.Parameters.AddWithValue(at);
        command.Parameters.AddWithValue(at.AddMilliseconds(1));
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));
        Assert.Equal(3, reader.GetInt64(0));
        Assert.Equal((short)MachineState.Running, Convert.ToInt16(reader.GetValue(1)));
        Assert.Equal(3, reader.GetInt64(2));
    }

    [Fact]
    public async Task Partition_maintenance_keeps_upcoming_days_and_drops_expired_ones()
    {
        var expired = new DateOnly(2020, 1, 1);
        await using (var create = DataSource.CreateCommand(TelemetryTable.CreatePartitionSql(expired)))
        {
            await create.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var (_, dropped) = await TelemetryTable.MaintainPartitionsAsync(DataSource, today, retentionDays: 3, TestContext.Current.CancellationToken);

        Assert.Contains(TelemetryTable.PartitionName(expired), dropped);
        var partitions = await PartitionNamesAsync();
        Assert.DoesNotContain(TelemetryTable.PartitionName(expired), partitions);
        for (var offset = -1; offset <= 2; offset++)
        {
            Assert.Contains(TelemetryTable.PartitionName(today.AddDays(offset)), partitions);
        }
    }

    private async Task<List<string>> PartitionNamesAsync()
    {
        await using var command = DataSource.CreateCommand(
            "SELECT inhrelid::regclass::text FROM pg_inherits WHERE inhparent = 'telemetry'::regclass");
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        var names = new List<string>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }
}

public sealed class TelemetryTableTests
{
    [Fact]
    public void Partition_names_round_trip_to_their_day()
    {
        var day = new DateOnly(2026, 12, 17);

        var name = TelemetryTable.PartitionName(day);

        Assert.Equal("telemetry_p20261217", name);
        Assert.True(TelemetryTable.TryParsePartitionDay(name, out var parsed));
        Assert.Equal(day, parsed);
    }

    [Theory]
    [InlineData("telemetry_default")]
    [InlineData("telemetry_p2026121")]
    [InlineData("telemetry_p20261340")]
    [InlineData("machines")]
    public void Other_tables_are_not_mistaken_for_day_partitions(string name) =>
        Assert.False(TelemetryTable.TryParsePartitionDay(name, out _));

    [Fact]
    public void Partition_bounds_cover_exactly_one_utc_day()
    {
        var sql = TelemetryTable.CreatePartitionSql(new DateOnly(2026, 12, 31));

        Assert.Contains("FROM ('2026-12-31 00:00:00+00') TO ('2027-01-01 00:00:00+00')", sql, StringComparison.Ordinal);
    }
}
