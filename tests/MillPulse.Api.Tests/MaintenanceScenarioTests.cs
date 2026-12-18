using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MillPulse.Api.Data;
using MillPulse.Core.Telemetry;

namespace MillPulse.Api.Tests;

/// <summary>The overheating and humidity scenarios, on a server of their own so the scenario rate limit starts empty.</summary>
[Collection(ApiCollection.Name)]
public sealed class MaintenanceScenarioTests(ApiFactory factory) : IDisposable
{
    private readonly WebApplicationFactory<Program> _server = factory.WithWebHostBuilder(_ => { });
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        factory.Simulator.Connected = true;
        factory.Simulator.Sent.Clear();
        _server.Dispose();
    }

    [Fact]
    public async Task Overheating_a_machine_sends_a_fault_to_that_machine()
    {
        using var client = _server.CreateClient();
        factory.Simulator.Sent.Clear();
        int id;
        await using (var scope = _server.Services.CreateAsyncScope())
        {
            id = await scope.ServiceProvider.GetRequiredService<MillDbContext>().Machines
                .Where(m => m.Code == "RB-12").Select(m => m.Id).SingleAsync(Ct);
        }

        var response = await client.PostAsJsonAsync("/api/scenarios/overheat", new { machineCode = "RB-12" }, Ct);
        var unknown = await client.PostAsJsonAsync("/api/scenarios/overheat", new { machineCode = "ZZ-99" }, Ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(new SimulatorCommand(SimulatorCommandType.Overheat, MachineId: id), Assert.Single(factory.Simulator.Sent));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task A_humidity_drift_is_sent_for_the_section()
    {
        using var client = _server.CreateClient();
        factory.Simulator.Sent.Clear();

        var response = await client.PostAsJsonAsync("/api/scenarios/humidity",
            new { sectionCode = "AC", change = -12, durationSeconds = 300 }, Ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(
            new SimulatorCommand(SimulatorCommandType.HumidityDrift, "AC", 300, Amount: -12),
            Assert.Single(factory.Simulator.Sent));
        var result = await response.Content.ReadFromJsonAsync<ScenarioResultBody>(Ct);
        Assert.Equal("Humidity in Winding is drifting down by 12 points for 5 minutes.", result!.Message);
    }

    [Theory]
    [InlineData("RA", 0, 600, HttpStatusCode.BadRequest)]
    [InlineData("RA", 40, 600, HttpStatusCode.BadRequest)]
    [InlineData("RA", 15, 10, HttpStatusCode.BadRequest)]
    [InlineData("ZZ", 15, 600, HttpStatusCode.NotFound)]
    public async Task Bad_humidity_drifts_are_rejected(string section, double change, int duration, HttpStatusCode expected)
    {
        using var client = _server.CreateClient();

        var response = await client.PostAsJsonAsync("/api/scenarios/humidity",
            new { sectionCode = section, change, durationSeconds = duration }, Ct);

        Assert.Equal(expected, response.StatusCode);
    }

    private sealed record ScenarioResultBody(string Message);
}
