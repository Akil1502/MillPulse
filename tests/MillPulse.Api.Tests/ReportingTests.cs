using System.Net;
using System.Net.Http.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MillPulse.Api.Data;
using MillPulse.Api.Downtime;
using MillPulse.Api.Reporting;
using MillPulse.Api.Telemetry;
using MillPulse.Core.Downtime;
using MillPulse.Core.Floor;
using MillPulse.Core.Shifts;
using MillPulse.Core.Telemetry;
using Npgsql;

namespace MillPulse.Api.Tests;

/// <summary>
/// Feeds a known pattern of readings for one machine into a past shift, rolls it up and checks the report:
/// RA-01 runs 10 minutes at 90% speed with 2% waste, breaks down for 5 minutes, then runs 5 more minutes.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ReportingTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly DateOnly Date = new(2026, 1, 5);
    private const string ShiftName = "A";
    private const double Rated = 26;

    private readonly HttpClient _client = factory.CreateClient();
    private ShiftWindow _shift = null!;
    private int _machineId;

    private T Service<T>() where T : notnull => factory.Services.GetRequiredService<T>();

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        _shift = Service<ShiftCalendar>().Shift(Date, ShiftName);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MillDbContext>();
            _machineId = await db.Machines.Where(m => m.Code == "RA-01").Select(m => m.Id).SingleAsync(ct);
        }

        await ExecuteAsync("DELETE FROM telemetry WHERE ts >= $1 AND ts < $2", _shift.Start, _shift.End);
        await ExecuteAsync("DELETE FROM machine_minutes WHERE bucket >= $1 AND bucket < $2", _shift.Start, _shift.End);
        await ExecuteAsync("DELETE FROM machine_shifts WHERE shift_start = $1", _shift.Start);
        await ExecuteAsync("DELETE FROM downtime_events WHERE started_at >= $1 AND started_at < $2", _shift.Start, _shift.End);

        var readings = new List<TelemetryMessage>();
        for (var second = 0; second < 20 * 60; second++)
        {
            var running = second is < 600 or >= 900;
            var output = running ? Rated * 0.9 / 3600 : 0;
            readings.Add(new TelemetryMessage(
                _machineId, _shift.Start.AddSeconds(second).ToUniversalTime(),
                running ? MachineState.Running : MachineState.Stopped,
                running ? StopCode.None : StopCode.Mechanical,
                running ? 17_100 : 0, output, running && second % 100 == 0 ? 1 : 0, 44, 55, output * 0.02));
        }

        var writer = factory.Services.GetServices<IHostedService>().OfType<TelemetryBatchWriter>().Single();
        await writer.WriteBatchAsync(readings, ct);

        var recorder = Service<DowntimeRecorder>();
        await recorder.WriteAsync(
        [
            new StopTransition(StopTransitionKind.Started, _machineId, _shift.Start.AddSeconds(600), MachineState.Stopped, StopCode.Mechanical),
            new StopTransition(StopTransitionKind.Ended, _machineId, _shift.Start.AddSeconds(900)),
        ], ct);

        var rollup = Service<RollupJob>();
        await rollup.RollUpMinutesAsync(_shift.Start, _shift.Start.AddMinutes(30), ct);
        await rollup.RollUpShiftAsync(_shift, ct);
    }

    public ValueTask DisposeAsync()
    {
        _client.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task ExecuteAsync(string sql, params DateTimeOffset[] values)
    {
        await using var command = Service<NpgsqlDataSource>().CreateCommand(sql);
        foreach (var value in values)
        {
            command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = value.ToUniversalTime() });
        }

        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private Task<ShiftReportDto?> GetReportAsync() =>
        _client.GetFromJsonAsync<ShiftReportDto>($"/api/reports/shift?date={Date:yyyy-MM-dd}&shift={ShiftName}",
            FloorEndpointTests.Json, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Minutes_and_shift_counters_add_up_to_the_readings()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MillDbContext>();

        var start = _shift.Start.ToUniversalTime();
        var minutes = await db.MachineMinutes.Where(m => m.MachineId == _machineId && m.Bucket >= start && m.Bucket < start.AddHours(1)).ToListAsync(ct);
        Assert.Equal(20, minutes.Count);
        Assert.All(minutes, m => Assert.Equal(60, m.ReportedSeconds));
        Assert.Equal(900, minutes.Sum(m => m.RunSeconds));
        Assert.Equal(300, minutes.Sum(m => m.BreakdownSeconds));

        var shift = await db.MachineShifts.SingleAsync(s => s.ShiftStart == start && s.MachineId == _machineId, ct);
        Assert.Equal(1200, shift.ReportedSeconds);
        Assert.Equal(900, shift.RunSeconds);
        Assert.Equal(Rated * 0.9 * 900 / 3600, shift.OutputKg, 2);
        Assert.Equal(Date, shift.ProductionDate);
    }

    [Fact]
    public async Task Rolling_up_again_gives_the_same_numbers()
    {
        var before = await GetReportAsync();

        await Service<RollupJob>().RollUpMinutesAsync(_shift.Start, _shift.Start.AddMinutes(30), TestContext.Current.CancellationToken);
        await Service<RollupJob>().RollUpShiftAsync(_shift, TestContext.Current.CancellationToken);

        var after = await GetReportAsync();
        Assert.Equal(before!.Plant, after!.Plant);
    }

    [Fact]
    public async Task Report_shows_oee_as_availability_times_performance_times_quality()
    {
        var report = await GetReportAsync();

        var machine = report!.Machines.Single(m => m.Id == _machineId);
        Assert.Equal(0.75, machine.Oee.Availability, 3);
        Assert.Equal(0.9, machine.Oee.Performance!.Value, 3);
        Assert.Equal(0.98, machine.Oee.Quality!.Value, 3);
        Assert.Equal(0.75 * 0.9 * 0.98, machine.Oee.Oee, 3);
        Assert.Equal(StopCode.Mechanical, machine.MainReason);
        Assert.False(report.InProgress);
        Assert.Equal("A", report.Shift);
        Assert.Equal(8, report.Hours.Count);
        Assert.NotNull(report.Hours[0].Oee);
        Assert.Null(report.Hours[1].Oee);
    }

    [Fact]
    public async Task Report_lists_downtime_by_reason_and_how_much_is_confirmed()
    {
        var report = await GetReportAsync();

        var loss = Assert.Single(report!.Losses);
        Assert.Equal(StopCode.Mechanical, loss.Reason);
        Assert.False(loss.Planned);
        Assert.Equal(5, loss.Minutes);
        Assert.Equal(0, loss.ConfirmedShare);
        Assert.Equal(0, report.ReasonsConfirmed);
    }

    [Fact]
    public async Task Confirming_the_reason_shows_in_the_report()
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MillDbContext>();
            var start = _shift.Start.ToUniversalTime();
            var stop = await db.DowntimeEvents.SingleAsync(e => e.MachineId == _machineId && e.StartedAt >= start && e.StartedAt < start.AddHours(1), ct);
            var response = await _client.PutAsJsonAsync($"/api/downtime/{stop.Id}/reason", new { code = "electrical" }, ct);
            response.EnsureSuccessStatusCode();
        }

        var report = await GetReportAsync();

        var loss = Assert.Single(report!.Losses);
        Assert.Equal(StopCode.Electrical, loss.Reason);
        Assert.Equal(1, loss.ConfirmedShare);
        Assert.Equal(1, report.ReasonsConfirmed);
        Assert.Equal(StopCode.Electrical, report.Machines.Single(m => m.Id == _machineId).MainReason);
    }

    [Fact]
    public async Task Excel_export_has_a_sheet_per_table()
    {
        var response = await _client.GetAsync($"/api/reports/shift.xlsx?date={Date:yyyy-MM-dd}&shift={ShiftName}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(ShiftReportWorkbook.ContentType, response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("millpulse-shift-2026-01-05-A.xlsx", response.Content.Headers.ContentDisposition?.FileNameStar);

        using var workbook = new XLWorkbook(await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken));
        Assert.Equal(["Summary", "Sections", "Machines", "Downtime", "Hours"], workbook.Worksheets.Select(w => w.Name));
        var machines = workbook.Worksheet("Machines");
        var row = machines.RowsUsed().Single(r => r.Cell(1).GetString() == "RA-01");
        Assert.Equal(0.75 * 0.9 * 0.98, row.Cell(3).GetDouble(), 3);
        Assert.Equal("Mechanical fault", row.Cell(12).GetString());
        Assert.Equal("Mechanical fault", workbook.Worksheet("Downtime").Cell(2, 1).GetString());
    }

    [Fact]
    public async Task Recent_shifts_start_with_the_current_one()
    {
        var shifts = await _client.GetFromJsonAsync<List<ShiftSummaryDto>>("/api/reports/shifts?count=4", FloorEndpointTests.Json, TestContext.Current.CancellationToken);

        Assert.Equal(4, shifts!.Count);
        var current = Service<ShiftCalendar>().ShiftAt(DateTimeOffset.UtcNow);
        Assert.Equal(current.Name, shifts[0].Shift);
        Assert.True(shifts.Zip(shifts.Skip(1)).All(p => p.First.Start > p.Second.Start));
    }

    [Theory]
    [InlineData("/api/reports/shift?date=2026-01-05&shift=D", HttpStatusCode.BadRequest)]
    [InlineData("/api/reports/shift?date=2099-01-01&shift=A", HttpStatusCode.NotFound)]
    [InlineData("/api/reports/shift.xlsx?date=2099-01-01&shift=A", HttpStatusCode.NotFound)]
    [InlineData("/api/reports/shift?shift=A", HttpStatusCode.BadRequest)]
    public async Task Bad_report_requests_are_rejected(string url, HttpStatusCode expected)
    {
        var response = await _client.GetAsync(url, TestContext.Current.CancellationToken);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Rollup_run_moves_the_watermark_to_the_last_complete_minute()
    {
        var job = Service<RollupJob>();

        var run = await job.RunOnceAsync(TestContext.Current.CancellationToken);

        var watermark = await job.ReadWatermarkAsync(TestContext.Current.CancellationToken);
        Assert.NotNull(watermark);
        Assert.Equal(0, watermark.Value.Second);
        Assert.InRange(DateTimeOffset.UtcNow - watermark.Value, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(125));
        if (run is not null)
        {
            Assert.Equal(watermark, run.To);
        }
    }
}
