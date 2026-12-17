using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http;
using MillPulse.Core.Telemetry;

namespace MillPulse.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class ScenarioEndpointTests(ApiFactory factory) : IDisposable
{
    private readonly HttpClient _client = factory.CreateClient();

    public void Dispose()
    {
        factory.Simulator.Connected = true;
        factory.Simulator.Sent.Clear();
        _client.Dispose();
    }

    [Fact]
    public async Task Power_cut_is_sent_to_the_simulator()
    {
        factory.Simulator.Sent.Clear();

        var response = await _client.PostAsJsonAsync("/api/scenarios/power-cut",
            new { sectionCode = "RA", durationSeconds = 30 }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var command = Assert.Single(factory.Simulator.Sent);
        Assert.Equal(new SimulatorCommand(SimulatorCommandType.PowerCut, "RA", 30), command);
    }

    [Fact]
    public async Task Power_cut_for_an_unknown_section_is_not_found()
    {
        var response = await _client.PostAsJsonAsync("/api/scenarios/power-cut",
            new { sectionCode = "ZZ", durationSeconds = 30 }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("RA", 5)]
    [InlineData("RA", 3600)]
    [InlineData("", 60)]
    public async Task Invalid_power_cut_requests_are_rejected_with_details(string section, int duration)
    {
        var response = await _client.PostAsJsonAsync("/api/scenarios/power-cut",
            new { sectionCode = section, durationSeconds = duration }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(TestContext.Current.CancellationToken);
        Assert.NotEmpty(problem!.Errors);
    }

    [Fact]
    public async Task Scenarios_fail_clearly_when_the_simulator_is_unreachable()
    {
        factory.Simulator.Connected = false;

        var response = await _client.PostAsync("/api/scenarios/restore", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Restore_sends_restore_all()
    {
        factory.Simulator.Sent.Clear();

        var response = await _client.PostAsync("/api/scenarios/restore", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(SimulatorCommandType.RestoreAll, Assert.Single(factory.Simulator.Sent).Type);
    }

    [Fact]
    public async Task Scenarios_are_rate_limited()
    {
        // A separate server, so its rate limiter starts empty and other tests are not affected.
        using var server = factory.WithWebHostBuilder(_ => { });
        using var client = server.CreateClient();

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 11; i++)
        {
            var response = await client.PostAsync("/api/scenarios/restore", null, TestContext.Current.CancellationToken);
            statuses.Add(response.StatusCode);
        }

        Assert.All(statuses.Take(10), s => Assert.Equal(HttpStatusCode.Accepted, s));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[^1]);
    }
}
