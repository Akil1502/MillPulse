using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MillPulse.Api.Data;
using MillPulse.Api.Replay;
using MillPulse.Api.Reporting;
using MillPulse.Api.Telemetry;
using MillPulse.Core.Alerts;
using MillPulse.Core.Floor;
using MillPulse.Core.Shifts;
using MillPulse.Core.Telemetry;
using Npgsql;

namespace MillPulse.Api.Tests;

/// <summary>
/// RA-02 runs 10 minutes at 90% speed with its motor warming a degree a minute, breaks down for 5, then runs 5
/// more, in a past shift. RA-03 stops for a reason an operator later corrected to doffing.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ReplayTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly DateOnly Date = new(2026, 1, 6);
    private const string ShiftName = "B";
    private const double Rated = 26;

    private readonly HttpClient _client = factory.CreateClient();
    private ShiftWindow _shift = null!;
    private int _ra02;
    private int _ra03;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private T Service<T>() where T : notnull => factory.Services.GetRequiredService<T>();

    public async ValueTask InitializeAsync()
    {
        _shift = Service<ShiftCalendar>().Shift(Date, ShiftName);
        var start = _shift.Start.ToUniversalTime();
        await ExecuteAsync("DELETE FROM telemetry WHERE ts >= $1 AND ts < $2", _shift.Start, _shift.End);
        await ExecuteAsync("DELETE FROM machine_minutes WHERE bucket >= $1 AND bucket < $2", _shift.Start, _shift.End);
        await ExecuteAsync("DELETE FROM downtime_events WHERE started_at >= $1 AND started_at < $2", _shift.Start, _shift.End);
        await ExecuteAsync("DELETE FROM alerts WHERE raised_at >= $1 AND raised_at < $2", _shift.Start, _shift.End.AddHours(1));

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MillDbContext>();
            _ra02 = await db.Machines.Where(m => m.Code == "RA-02").Select(m => m.Id).SingleAsync(Ct);
            _ra03 = await db.Machines.Where(m => m.Code == "RA-03").Select(m => m.Id).SingleAsync(Ct);
            var sectionId = await db.Sections.Where(s => s.Code == "RA").Select(s => s.Id).SingleAsync(Ct);

            db.DowntimeEvents.AddRange(
                new DowntimeEvent
                {
                    MachineId = _ra02, StartedAt = start.AddMinutes(10), EndedAt = start.AddMinutes(15),
                    State = MachineState.Stopped, ReportedCode = StopCode.Mechanical,
                },
                new DowntimeEvent
                {
                    MachineId = _ra03, StartedAt = start.AddMinutes(2), EndedAt = start.AddMinutes(6),
                    State = MachineState.Stopped, ReportedCode = StopCode.Mechanical, ConfirmedCode = StopCode.Doffing,
                });
            db.Alerts.AddRange(
                Alert(sectionId, start.AddMinutes(8), start.AddMinutes(12)),
                Alert(sectionId, _shift.End.ToUniversalTime().AddMinutes(30), null));
            await db.SaveChangesAsync(Ct);
        }

        var readings = new List<TelemetryMessage>();
        for (var second = 0; second < 20 * 60; second++)
        {
            var running = second is < 600 or >= 900;
            var output = running ? Rated * 0.9 / 3600 : 0;
            readings.Add(new TelemetryMessage(
                _ra02, _shift.Start.AddSeconds(second).ToUniversalTime(),
                running ? MachineState.Running : MachineState.Stopped,
                running ? StopCode.None : StopCode.Mechanical,
                running ? 17_100 : 0, output, running && second % 100 == 0 ? 1 : 0, 44 + second / 60.0, 57, 0));
        }

        var writer = factory.Services.GetServices<IHostedService>().OfType<TelemetryBatchWriter>().Single();
        await writer.WriteBatchAsync(readings, Ct);
        var rollup = Service<RollupJob>();
        await rollup.RollUpMinutesAsync(_shift.Start, _shift.Start.AddMinutes(30), Ct);
        // The replay covers the shift up to the rollup watermark, which a normal run moves to the last minute.
        await rollup.RunOnceAsync(Ct);
    }

    public ValueTask DisposeAsync()
    {
        _client.Dispose();
        return ValueTask.CompletedTask;
    }

    private Alert Alert(int sectionId, DateTimeOffset raised, DateTimeOffset? resolved) => new()
    {
        Rule = AlertRule.MotorTemperature,
        Severity = AlertSeverity.Warning,
        SubjectKey = $"machine:{_ra02}",
        SectionId = sectionId,
        MachineId = _ra02,
        Message = "Motor at 56.0 °C, 11.0 °C above normal.",
        Value = 56,
        Limit = 55,
        RaisedAt = raised,
        UpdatedAt = raised,
        ResolvedAt = resolved,
    };

    private async Task ExecuteAsync(string sql, params DateTimeOffset[] values)
    {
        await using var command = Service<NpgsqlDataSource>().CreateCommand(sql);
        foreach (var value in values)
        {
            command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = value.ToUniversalTime() });
        }

        await command.ExecuteNonQueryAsync(Ct);
    }

    private async Task<ReplayDto> GetReplayAsync(string query = $"date=2026-01-06&shift={ShiftName}") =>
        (await _client.GetFromJsonAsync<ReplayDto>($"/api/replay?{query}", FloorEndpointTests.Json, Ct))!;

    [Fact]
    public async Task A_finished_shift_replays_all_480_minutes()
    {
        var replay = await GetReplayAsync();

        Assert.Equal(480, replay.Minutes);
        Assert.False(replay.InProgress);
        Assert.True(replay.HasData);
        Assert.Equal(_shift.Start, replay.Start);
        Assert.Equal(210, replay.Machines.Count);
    }

    [Fact]
    public async Task Each_minute_carries_efficiency_breaks_and_the_hottest_motor_reading()
    {
        var machine = Assert.Single((await GetReplayAsync()).Machines, m => m.Id == _ra02);

        Assert.All(machine.Efficiency[..10], e => Assert.Equal(900, e));
        Assert.All(machine.Efficiency[10..15], e => Assert.Equal(0, e));
        Assert.All(machine.Efficiency[15..20], e => Assert.Equal(900, e));
        Assert.Null(machine.Efficiency[20]);
        Assert.Equal(9, machine.Breaks.Sum());
        Assert.Equal(44 + 59 / 60.0, machine.TemperatureC[0]!.Value, 1);
        Assert.Equal(44 + 599 / 60.0, machine.TemperatureC[9]!.Value, 1);
    }

    [Fact]
    public async Task Section_humidity_is_the_average_of_the_machines_reporting()
    {
        var section = Assert.Single((await GetReplayAsync()).Sections, s => s.Code == "RA");

        Assert.Equal(57, section.HumidityPct[0]);
        Assert.Null(section.HumidityPct[25]);
    }

    [Fact]
    public async Task Stops_come_to_the_second_with_the_reason_operators_confirmed()
    {
        var stops = (await GetReplayAsync()).Stops;

        Assert.Contains(new ReplayStopDto(_ra02, 600, 900, MachineState.Stopped, StopCode.Mechanical), stops);
        Assert.Contains(new ReplayStopDto(_ra03, 120, 360, MachineState.Idle, StopCode.Doffing), stops);
    }

    [Fact]
    public async Task Only_alerts_open_during_the_shift_are_included()
    {
        var alerts = (await GetReplayAsync()).Alerts;

        var alert = Assert.Single(alerts);
        Assert.Equal(_shift.Start.AddMinutes(8), alert.RaisedAt);
    }

    [Fact]
    public async Task Any_instant_finds_its_shift()
    {
        var replay = await GetReplayAsync($"at={Uri.EscapeDataString(_shift.Start.AddHours(3).ToString("O"))}");

        Assert.Equal(Date, replay.Date);
        Assert.Equal(ShiftName, replay.Shift);
    }

    [Theory]
    [InlineData("date=2026-01-06&shift=D", HttpStatusCode.BadRequest)]
    [InlineData("date=2026-01-06", HttpStatusCode.BadRequest)]
    [InlineData("date=2099-01-01&shift=A", HttpStatusCode.NotFound)]
    public async Task Bad_replay_requests_are_rejected(string query, HttpStatusCode expected)
    {
        var response = await _client.GetAsync($"/api/replay?{query}", Ct);

        Assert.Equal(expected, response.StatusCode);
    }
}
