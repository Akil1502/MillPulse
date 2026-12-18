using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MillPulse.Api.Data;
using MillPulse.Api.Downtime;
using MillPulse.Api.Maintenance;
using MillPulse.Api.Scaling;
using MillPulse.Core.Alerts;
using MillPulse.Core.Downtime;
using MillPulse.Core.Floor;
using MillPulse.Core.Telemetry;

namespace MillPulse.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class ScalingTests(ApiFactory factory) : IDisposable
{
    private readonly HttpClient _client = factory.CreateClient();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _client.Dispose();

    private static LeaderElection Election(Leadership leadership, ILeaderBuffer? buffer = null, TimeSpan? uncertainRetry = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:millpulse"] = ApiFactory.ConnectionString })
            .Build();
        return new LeaderElection(
            leadership,
            buffer ?? new CountingBuffer(),
            configuration,
            Options.Create(new LeadershipOptions
            {
                CheckInterval = TimeSpan.FromMilliseconds(200),
                UncertainRetry = uncertainRetry ?? TimeSpan.FromSeconds(1),
            }),
            TimeProvider.System,
            NullLogger<LeaderElection>.Instance);
    }

    private sealed class CountingBuffer : ILeaderBuffer
    {
        public int Requeues;

        public int RequeueRecent()
        {
            Interlocked.Increment(ref Requeues);
            return 0;
        }
    }

    /// <summary>Cuts the leader off, as a database restart would: kills the connection that holds the lock.</summary>
    private static async Task CutOffLeaderAsync()
    {
        await using var dataSource = Npgsql.NpgsqlDataSource.Create(ApiFactory.ConnectionString);
        await using var command = dataSource.CreateCommand("""
            SELECT count(pg_terminate_backend(pid)) FROM pg_locks
            WHERE locktype = 'advisory' AND granted AND classid::bigint * 4294967296 + objid::bigint = $1
              AND database = (SELECT oid FROM pg_database WHERE datname = current_database())
            """);
        command.Parameters.Add(new Npgsql.NpgsqlParameter<long> { TypedValue = LeaderElection.LockKey });
        Assert.Equal(1L, await command.ExecuteScalarAsync(Ct));
    }

    private static async Task StopAllAsync(params LeaderElection[] elections)
    {
        foreach (var election in elections)
        {
            await election.StopAsync(CancellationToken.None);
            election.Dispose();
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        for (var i = 0; i < 50 && !condition(); i++)
        {
            await Task.Delay(100, Ct);
        }

        Assert.True(condition(), what);
    }

    [Fact]
    public async Task Two_instances_elect_one_leader_and_the_other_takes_over_when_it_stops()
    {
        var first = new Leadership();
        var second = new Leadership();
        var electFirst = Election(first);
        var electSecond = Election(second);

        try
        {
            await electFirst.StartAsync(Ct);
            await WaitUntilAsync(() => first.IsLeader, "the first instance leads");
            await electSecond.StartAsync(Ct);
            await Task.Delay(700, Ct);
            Assert.False(second.IsLeader);

            await electFirst.StopAsync(Ct);
            Assert.False(first.IsLeader);
            await WaitUntilAsync(() => second.IsLeader, "the second instance takes over");
        }
        finally
        {
            await StopAllAsync(electFirst, electSecond);
        }
    }

    [Fact]
    public async Task A_leader_cut_off_from_the_database_keeps_its_queue_and_resumes_if_nobody_took_over()
    {
        var leadership = new Leadership();
        var changes = new List<bool>();
        leadership.Changed += changes.Add;
        var buffer = new CountingBuffer();
        var election = Election(leadership, buffer);
        try
        {
            await election.StartAsync(Ct);
            await WaitUntilAsync(() => leadership.IsLeader, "it leads");

            await CutOffLeaderAsync();

            await WaitUntilAsync(() => changes.Count == 3, "it lost and regained the lead");
            Assert.Equal([true, false, true], changes);
            // Its own queue is intact, so resuming does not re-write anything; only the first election did.
            Assert.Equal(1, buffer.Requeues);
        }
        finally
        {
            await StopAllAsync(election);
        }
    }

    [Fact]
    public async Task A_leader_that_lost_the_lock_steps_down_and_the_new_leader_rewrites_the_last_seconds()
    {
        var first = new Leadership();
        var second = new Leadership();
        var firstBuffer = new CountingBuffer();
        var secondBuffer = new CountingBuffer();
        // The cut-off leader waits longer before retrying than the other takes, so the takeover is certain.
        var electFirst = Election(first, firstBuffer, uncertainRetry: TimeSpan.FromSeconds(3));
        var electSecond = Election(second, secondBuffer);
        try
        {
            await electFirst.StartAsync(Ct);
            await WaitUntilAsync(() => first.IsLeader, "the first instance leads");
            await electSecond.StartAsync(Ct);

            await CutOffLeaderAsync();

            await WaitUntilAsync(() => second.IsLeader, "the second instance takes over");
            await WaitUntilAsync(() => first.State == LeaderState.Follower, "the first steps down");
            Assert.Equal(1, secondBuffer.Requeues);
            Assert.Equal(1, firstBuffer.Requeues);
        }
        finally
        {
            await StopAllAsync(electFirst, electSecond);
        }
    }

    [Fact]
    public async Task Writing_the_same_readings_twice_stores_them_once()
    {
        var writer = factory.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>()
            .OfType<Telemetry.TelemetryBatchWriter>().Single();
        var dataSource = factory.Services.GetRequiredService<Npgsql.NpgsqlDataSource>();
        var at = new DateTimeOffset(2026, 1, 7, 3, 0, 0, TimeSpan.Zero);
        await using (var cleanup = dataSource.CreateCommand("DELETE FROM telemetry WHERE ts >= $1 AND ts < $2"))
        {
            cleanup.Parameters.Add(new Npgsql.NpgsqlParameter<DateTimeOffset> { TypedValue = at });
            cleanup.Parameters.Add(new Npgsql.NpgsqlParameter<DateTimeOffset> { TypedValue = at.AddMinutes(1) });
            await cleanup.ExecuteNonQueryAsync(Ct);
        }

        TelemetryMessage Reading(int second) => new(1, at.AddSeconds(second), MachineState.Running, StopCode.None, 17_000, 0.007, 0, 44, 55);

        Assert.Equal(10, await writer.WriteBatchAsync([.. Enumerable.Range(0, 10).Select(Reading)], Ct));
        Assert.Equal(0, await writer.WriteBatchAsync([.. Enumerable.Range(0, 10).Select(Reading)], Ct));
        Assert.Equal(5, await writer.WriteBatchAsync([.. Enumerable.Range(5, 10).Select(Reading)], Ct));

        await using var count = dataSource.CreateCommand("SELECT count(*) FROM telemetry WHERE machine_id = 1 AND ts >= $1 AND ts < $2");
        count.Parameters.Add(new Npgsql.NpgsqlParameter<DateTimeOffset> { TypedValue = at });
        count.Parameters.Add(new Npgsql.NpgsqlParameter<DateTimeOffset> { TypedValue = at.AddMinutes(1) });
        Assert.Equal(15L, await count.ExecuteScalarAsync(Ct));
    }

    [Fact]
    public void Every_instance_keeps_the_last_fifteen_seconds_to_rewrite_when_it_takes_over()
    {
        var pipeline = factory.Services.GetRequiredService<Telemetry.TelemetryPipeline>();
        var now = new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
        for (var second = -30; second <= 0; second++)
        {
            pipeline.Remember(new TelemetryMessage(2, now.AddSeconds(second), MachineState.Running, StopCode.None, 0, 0, 0, 40, 55));
        }

        while (pipeline.Reader.TryRead(out _))
        {
        }

        var requeued = pipeline.RequeueRecent();
        var queued = new List<DateTimeOffset>();
        while (pipeline.Reader.TryRead(out var message))
        {
            queued.Add(message.Timestamp);
        }

        Assert.Equal(16, requeued);
        Assert.Equal(now.AddSeconds(-15), queued.Min());
        Assert.Equal(now, queued.Max());
    }

    [Fact]
    public async Task A_new_leader_brings_the_stored_stops_in_line_with_what_it_sees()
    {
        var now = DateTimeOffset.UtcNow;
        Dictionary<string, int> ids;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MillDbContext>();
            ids = await db.Machines.Where(m => m.Code == "BR-01" || m.Code == "BR-02" || m.Code == "CD-01" || m.Code == "CD-02")
                .ToDictionaryAsync(m => m.Code, m => m.Id, Ct);
            await db.DowntimeEvents.Where(e => ids.Values.Contains(e.MachineId)).ExecuteDeleteAsync(Ct);
            db.DowntimeEvents.AddRange(
                Open(ids["BR-01"], StopCode.Mechanical, now.AddMinutes(-10)),
                Open(ids["BR-02"], StopCode.Electrical, now.AddMinutes(-5)),
                Open(ids["CD-02"], StopCode.QualityStop, now.AddMinutes(-3)));
            await db.SaveChangesAsync(Ct);
        }

        // What this instance has seen on the floor: BR-01 running again, BR-02 still down, CD-01 newly down.
        var tracker = factory.Services.GetRequiredService<StopTracker>();
        void Read(string code, DateTimeOffset at, StopCode stop) => tracker.Observe(new TelemetryMessage(
            ids[code], at, StopCodes.StateFor(stop), stop, 0, 0, 0, 40, 55));
        Read("BR-01", now.AddMinutes(-2), StopCode.None);
        Read("BR-02", now.AddMinutes(-4), StopCode.Electrical);
        Read("CD-01", now.AddMinutes(-1), StopCode.Doffing);

        await factory.Services.GetRequiredService<DowntimeRecorder>().ReconcileAsync(Ct);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MillDbContext>();
            var events = await db.DowntimeEvents.AsNoTracking().Where(e => ids.Values.Contains(e.MachineId)).ToListAsync(Ct);
            var br01 = Assert.Single(events, e => e.MachineId == ids["BR-01"]);
            Assert.Equal(now.AddMinutes(-2), br01.EndedAt!.Value, TimeSpan.FromMilliseconds(1));
            Assert.Null(Assert.Single(events, e => e.MachineId == ids["BR-02"]).EndedAt);
            var cd01 = Assert.Single(events, e => e.MachineId == ids["CD-01"]);
            Assert.Equal((MachineState.Idle, StopCode.Doffing), (cd01.State, cd01.ReportedCode));
            Assert.Null(cd01.EndedAt);
            var cd02 = Assert.Single(events, e => e.MachineId == ids["CD-02"]);
            Assert.Equal(cd02.StartedAt, cd02.EndedAt);
            await db.DowntimeEvents.Where(e => ids.Values.Contains(e.MachineId)).ExecuteDeleteAsync(Ct);
        }
    }

    private static DowntimeEvent Open(int machineId, StopCode code, DateTimeOffset at) => new()
    {
        MachineId = machineId,
        StartedAt = at,
        State = StopCodes.StateFor(code),
        ReportedCode = code,
    };

    [Fact]
    public async Task Diagnostics_say_which_instance_answered_and_whether_it_leads()
    {
        var response = await _client.GetAsync("/api/diagnostics", Ct);
        var diagnostics = await response.Content.ReadFromJsonAsync<DiagnosticsDto>(FloorEndpointTests.Json, Ct);

        Assert.Equal("test-api", Assert.Single(response.Headers.GetValues(DiagnosticsEndpoints.InstanceHeader)));
        Assert.Equal("test-api", diagnostics!.Instance);
        Assert.True(diagnostics.Leader);
        Assert.Equal(210, diagnostics.Machines);
    }

    [Fact]
    public async Task Changing_an_alert_tells_the_other_instances()
    {
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<MillDbContext>().Alerts.ExecuteDeleteAsync(Ct);
        }

        factory.Changes.Published.Clear();
        var condition = new AlertCondition(AlertRule.Humidity, AlertSeverity.Warning, "RB", null, 62, 60, "Humidity 62.0%.");

        await factory.Services.GetRequiredService<AlertService>().ApplyAsync([condition], DateTimeOffset.UtcNow, true, Ct);

        Assert.Equal([ChangeTopics.Alerts], factory.Changes.Published);
    }
}
