using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MillPulse.Api.Data;
using MillPulse.Api.Downtime;
using MillPulse.Core.Downtime;
using MillPulse.Core.Floor;

namespace MillPulse.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class DowntimeTests(ApiFactory factory) : IAsyncLifetime
{
    private readonly HttpClient _client = factory.CreateClient();
    private DowntimeRecorder Recorder => factory.Services.GetRequiredService<DowntimeRecorder>();
    private int _machineId;

    public async ValueTask InitializeAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MillDbContext>();
        _machineId = await db.Machines.Where(m => m.Code == "RB-60").Select(m => m.Id).SingleAsync(TestContext.Current.CancellationToken);
        await db.DowntimeEvents.Where(e => e.MachineId == _machineId).ExecuteDeleteAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await Recorder.WriteAsync([new StopTransition(StopTransitionKind.Ended, _machineId, DateTimeOffset.UtcNow)], CancellationToken.None);
        _client.Dispose();
    }

    private async Task<DowntimeEventDto> OpenStopAsync(StopCode code, TimeSpan ago)
    {
        await Recorder.WriteAsync(
            [new StopTransition(StopTransitionKind.Started, _machineId, DateTimeOffset.UtcNow - ago, StopCodes.StateFor(code), code)],
            TestContext.Current.CancellationToken);
        var section = await _client.GetFromJsonAsync<SectionDowntimeDto>("/api/downtime?section=RB", FloorEndpointTests.Json, TestContext.Current.CancellationToken);
        return section!.Events.First(e => e.MachineId == _machineId);
    }

    [Fact]
    public async Task A_long_breakdown_asks_for_a_reason_until_an_operator_confirms_one()
    {
        var stop = await OpenStopAsync(StopCode.Mechanical, TimeSpan.FromMinutes(3));
        Assert.True(stop.NeedsReason);
        Assert.Null(stop.EndedAt);
        Assert.InRange(stop.DurationSeconds, 179, 200);

        var response = await _client.PutAsJsonAsync($"/api/downtime/{stop.Id}/reason", new { code = "electrical" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var confirmed = await response.Content.ReadFromJsonAsync<DowntimeEventDto>(FloorEndpointTests.Json, TestContext.Current.CancellationToken);
        Assert.Equal(StopCode.Electrical, confirmed!.ConfirmedCode);
        Assert.Equal(StopCode.Electrical, confirmed.Reason);
        Assert.Equal(StopCode.Mechanical, confirmed.ReportedCode);
        Assert.False(confirmed.NeedsReason);
    }

    [Theory]
    [InlineData(StopCode.Mechanical, 20)]
    [InlineData(StopCode.Doffing, 300)]
    [InlineData(StopCode.PowerFailure, 300)]
    public async Task Short_breakdowns_planned_stops_and_power_cuts_need_no_reason(StopCode code, int secondsAgo)
    {
        var stop = await OpenStopAsync(code, TimeSpan.FromSeconds(secondsAgo));

        Assert.False(stop.NeedsReason);
    }

    [Fact]
    public async Task A_new_stop_closes_the_machines_previous_one()
    {
        await OpenStopAsync(StopCode.Doffing, TimeSpan.FromMinutes(5));
        await OpenStopAsync(StopCode.Mechanical, TimeSpan.FromMinutes(2));

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MillDbContext>();
        var stops = await db.DowntimeEvents.Where(e => e.MachineId == _machineId).OrderBy(e => e.StartedAt).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, stops.Count);
        Assert.Equal(stops[1].StartedAt, stops[0].EndedAt);
        Assert.Null(stops[1].EndedAt);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("notAReason")]
    public async Task Invalid_reasons_are_rejected(string code)
    {
        var stop = await OpenStopAsync(StopCode.Mechanical, TimeSpan.FromMinutes(2));

        var response = await _client.PutAsJsonAsync($"/api/downtime/{stop.Id}/reason", new { code }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_stops_and_sections_are_not_found()
    {
        var reason = await _client.PutAsJsonAsync("/api/downtime/999999999/reason", new { code = "mechanical" }, TestContext.Current.CancellationToken);
        var section = await _client.GetAsync("/api/downtime?section=ZZ", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, reason.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, section.StatusCode);
    }
}
