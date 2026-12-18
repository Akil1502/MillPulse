using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MillPulse.Api.Data;
using MillPulse.Api.Maintenance;
using MillPulse.Core.Alerts;
using MillPulse.Core.Telemetry;

namespace MillPulse.Api.Tests;

/// <summary>Alerts from raising to resolving, what people do with them, and work orders.</summary>
[Collection(ApiCollection.Name)]
public sealed class MaintenanceTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private readonly HttpClient _client = factory.CreateClient();
    private int _ra07;
    private int _ra08;

    private AlertService Alerts => factory.Services.GetRequiredService<AlertService>();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MillDbContext>();
        await db.WorkOrders.ExecuteDeleteAsync(Ct);
        await db.Alerts.ExecuteDeleteAsync(Ct);
        _ra07 = await db.Machines.Where(m => m.Code == "RA-07").Select(m => m.Id).SingleAsync(Ct);
        _ra08 = await db.Machines.Where(m => m.Code == "RA-08").Select(m => m.Id).SingleAsync(Ct);
        factory.Simulator.Sent.Clear();
    }

    public ValueTask DisposeAsync()
    {
        _client.Dispose();
        return ValueTask.CompletedTask;
    }

    private static AlertCondition Hot(int machineId, double celsius, AlertSeverity severity = AlertSeverity.Warning) => new(
        AlertRule.MotorTemperature, severity, "RA", machineId, celsius, 55,
        $"Motor at {celsius:0.0} °C, {celsius - 45:0.0} °C above normal.");

    private Task<List<AlertDto>?> OpenAlertsAsync() =>
        _client.GetFromJsonAsync<List<AlertDto>>("/api/alerts", FloorEndpointTests.Json, Ct);

    private async Task<AlertDto> RaiseAsync(AlertCondition condition, DateTimeOffset at)
    {
        await Alerts.ApplyAsync([condition], at, canResolve: false, Ct);
        return (await OpenAlertsAsync())!.Single(a => a.MachineId == condition.MachineId && a.Rule == condition.Rule);
    }

    [Fact]
    public async Task A_condition_raises_one_alert_that_follows_it_until_it_clears()
    {
        var raised = await Alerts.ApplyAsync([Hot(_ra07, 57)], Now, canResolve: true, Ct);
        Assert.Equal(1, raised.Raised);
        var alert = Assert.Single((await OpenAlertsAsync())!);
        Assert.Equal("RA-07", alert.MachineCode);
        Assert.Equal("RA", alert.SectionCode);
        Assert.Equal("Ring Spinning A", alert.SectionName);
        Assert.Equal(AlertSeverity.Warning, alert.Severity);
        Assert.Contains(factory.Services.GetRequiredService<AlertFeed>().Open, a => a.Id == alert.Id);

        var updated = await Alerts.ApplyAsync([Hot(_ra07, 72, AlertSeverity.Critical)], Now.AddSeconds(5), canResolve: true, Ct);
        Assert.Equal(new AlertChanges(0, 1, 0, 0), updated);
        var hotter = Assert.Single((await OpenAlertsAsync())!);
        Assert.Equal(alert.Id, hotter.Id);
        Assert.Equal(AlertSeverity.Critical, hotter.Severity);
        Assert.Equal("Motor at 72.0 °C, 27.0 °C above normal.", hotter.Message);

        Assert.False((await Alerts.ApplyAsync([], Now.AddSeconds(10), canResolve: false, Ct)).Any);
        Assert.Single((await OpenAlertsAsync())!);

        Assert.Equal(1, (await Alerts.ApplyAsync([], Now.AddSeconds(15), canResolve: true, Ct)).Resolved);
        Assert.Empty((await OpenAlertsAsync())!);
        var history = await _client.GetFromJsonAsync<List<AlertDto>>("/api/alerts?open=false", FloorEndpointTests.Json, Ct);
        Assert.NotNull(Assert.Single(history!, a => a.Id == alert.Id).ResolvedAt);
    }

    [Fact]
    public async Task Alerts_nobody_acknowledges_escalate_by_themselves_after_ten_minutes()
    {
        var earlier = Now.AddMinutes(-11);
        await Alerts.ApplyAsync([Hot(_ra07, 57), Hot(_ra08, 57)], earlier, canResolve: true, Ct);
        var seen = (await OpenAlertsAsync())!.Single(a => a.MachineId == _ra08);
        (await _client.PostAsync($"/api/alerts/{seen.Id}/acknowledge", null, Ct)).EnsureSuccessStatusCode();

        var changes = await Alerts.ApplyAsync([Hot(_ra07, 57), Hot(_ra08, 57)], Now, canResolve: true, Ct);

        Assert.Equal(1, changes.Escalated);
        var open = (await OpenAlertsAsync())!;
        var ignored = open.Single(a => a.MachineId == _ra07);
        Assert.NotNull(ignored.EscalatedAt);
        Assert.True(ignored.AutoEscalated);
        Assert.Null(open.Single(a => a.MachineId == _ra08).EscalatedAt);
    }

    [Fact]
    public async Task People_acknowledge_and_escalate_open_alerts_but_not_resolved_ones()
    {
        var alert = await RaiseAsync(Hot(_ra07, 57), Now);

        var acknowledged = await (await _client.PostAsync($"/api/alerts/{alert.Id}/acknowledge", null, Ct))
            .Content.ReadFromJsonAsync<AlertDto>(FloorEndpointTests.Json, Ct);
        var escalated = await (await _client.PostAsync($"/api/alerts/{alert.Id}/escalate", null, Ct))
            .Content.ReadFromJsonAsync<AlertDto>(FloorEndpointTests.Json, Ct);

        Assert.NotNull(acknowledged!.AcknowledgedAt);
        Assert.NotNull(escalated!.EscalatedAt);
        Assert.False(escalated.AutoEscalated);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync("/api/alerts/999999999/acknowledge", null, Ct)).StatusCode);

        await Alerts.ApplyAsync([], Now.AddSeconds(5), canResolve: true, Ct);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.PostAsync($"/api/alerts/{alert.Id}/escalate", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task A_work_order_raised_from_a_critical_alert_is_urgent_and_raised_only_once()
    {
        var alert = await RaiseAsync(Hot(_ra07, 72, AlertSeverity.Critical), Now);

        var response = await _client.PostAsync($"/api/alerts/{alert.Id}/work-order", null, Ct);
        var again = await _client.PostAsync($"/api/alerts/{alert.Id}/work-order", null, Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var order = await response.Content.ReadFromJsonAsync<WorkOrderDto>(FloorEndpointTests.Json, Ct);
        Assert.Equal("RA-07: motor running hot", order!.Title);
        Assert.Equal(alert.Message, order.Description);
        Assert.Equal(WorkOrderPriority.Urgent, order.Priority);
        Assert.Equal(WorkOrderStatus.Open, order.Status);
        Assert.Equal(AlertRule.MotorTemperature, order.AlertRule);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        var linked = Assert.Single((await OpenAlertsAsync())!);
        Assert.Equal(order.Id, linked.WorkOrderId);
        Assert.Equal(WorkOrderStatus.Open, linked.WorkOrderStatus);
        Assert.NotNull(linked.AcknowledgedAt);
    }

    [Fact]
    public async Task A_work_order_goes_from_open_to_done_and_finishing_it_repairs_the_machine()
    {
        var created = await _client.PostAsJsonAsync("/api/work-orders",
            new { title = "RA-07: replace drafting roller bearing", machineId = _ra07, priority = "urgent" }, Ct);
        var order = await created.Content.ReadFromJsonAsync<WorkOrderDto>(FloorEndpointTests.Json, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("RA-07", order!.MachineCode);
        Assert.Equal(WorkOrderPriority.Urgent, order.Priority);

        var started = await (await _client.PostAsync($"/api/work-orders/{order.Id}/start", null, Ct))
            .Content.ReadFromJsonAsync<WorkOrderDto>(FloorEndpointTests.Json, Ct);
        Assert.Equal(WorkOrderStatus.InProgress, started!.Status);
        Assert.NotNull(started.StartedAt);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.PostAsync($"/api/work-orders/{order.Id}/start", null, Ct)).StatusCode);

        var done = await (await _client.PostAsJsonAsync($"/api/work-orders/{order.Id}/complete", new { notes = "Bearing replaced." }, Ct))
            .Content.ReadFromJsonAsync<WorkOrderDto>(FloorEndpointTests.Json, Ct);
        Assert.Equal(WorkOrderStatus.Done, done!.Status);
        Assert.Equal("Bearing replaced.", done.Notes);
        Assert.NotNull(done.CompletedAt);
        Assert.Equal(new SimulatorCommand(SimulatorCommandType.Repair, MachineId: _ra07), Assert.Single(factory.Simulator.Sent));
        Assert.Equal(HttpStatusCode.Conflict,
            (await _client.PostAsJsonAsync($"/api/work-orders/{order.Id}/complete", new { }, Ct)).StatusCode);

        var listed = await _client.GetFromJsonAsync<List<WorkOrderDto>>("/api/work-orders", FloorEndpointTests.Json, Ct);
        Assert.Contains(listed!, w => w.Id == order.Id && w.Status == WorkOrderStatus.Done);
    }

    [Fact]
    public async Task Work_orders_for_room_equipment_name_a_section_and_repair_no_machine()
    {
        var created = await _client.PostAsJsonAsync("/api/work-orders",
            new { title = "RA humidification: clean the nozzles", sectionCode = "RA" }, Ct);
        var order = await created.Content.ReadFromJsonAsync<WorkOrderDto>(FloorEndpointTests.Json, Ct);

        await _client.PostAsJsonAsync($"/api/work-orders/{order!.Id}/complete", new { }, Ct);

        Assert.Equal("RA", order.SectionCode);
        Assert.Null(order.MachineId);
        Assert.Equal(WorkOrderPriority.Normal, order.Priority);
        Assert.Empty(factory.Simulator.Sent);
    }

    [Theory]
    [InlineData("""{ "title": "Check it" }""", HttpStatusCode.BadRequest)]
    [InlineData("""{ "title": "x", "sectionCode": "RA" }""", HttpStatusCode.BadRequest)]
    [InlineData("""{ "title": "Check it", "machineId": 999999 }""", HttpStatusCode.NotFound)]
    [InlineData("""{ "title": "Check it", "sectionCode": "ZZ" }""", HttpStatusCode.NotFound)]
    public async Task Incomplete_work_orders_are_rejected(string body, HttpStatusCode expected)
    {
        var response = await _client.PostAsync("/api/work-orders",
            new StringContent(body, System.Text.Encoding.UTF8, "application/json"), Ct);

        Assert.Equal(expected, response.StatusCode);
    }
}
