using System.Net;
using Microsoft.AspNetCore.Hosting;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MillPulse.Api.Floor;
using MillPulse.Core.Floor;

namespace MillPulse.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class FloorEndpointTests(ApiFactory factory)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Floor_layout_lists_every_section_and_machine_in_process_order()
    {
        var layout = await _client.GetFromJsonAsync<FloorLayoutDto>("/api/floor", Json, TestContext.Current.CancellationToken);

        Assert.NotNull(layout);
        Assert.Equal(["BR", "CD", "DF", "SF", "RA", "RB", "AC"], layout.Sections.Select(s => s.Code));
        Assert.Equal(210, layout.Sections.Sum(s => s.Machines.Count));
        var ring = layout.Sections.Single(s => s.Code == "RA");
        Assert.Equal("Spindle speed", ring.SpeedLabel);
        Assert.Equal("RA-01", ring.Machines[0].Code);
    }

    [Fact]
    public async Task Machine_catalog_sends_kinds_as_camel_case_strings()
    {
        using var gateway = factory.CreateAnonymousClient();
        gateway.DefaultRequestHeaders.Add(Users.GatewayKeyHandler.Header, ApiFactory.GatewayKey);

        var json = await gateway.GetStringAsync("/api/machines", TestContext.Current.CancellationToken);

        Assert.Contains("\"kind\":\"ringFrame\"", json, StringComparison.Ordinal);
        var machines = JsonSerializer.Deserialize<List<CatalogMachineDto>>(json, Json);
        Assert.Equal(210, machines!.Count);
        Assert.Equal(60, machines.Count(m => m.Kind == MachineKind.RingFrame && m.SectionCode == "RA"));
    }

    [Fact]
    public async Task Live_floor_returns_a_state_for_every_machine()
    {
        var live = await _client.GetFromJsonAsync<FloorSnapshotDto>("/api/floor/live", Json, TestContext.Current.CancellationToken);

        Assert.Equal(210, live!.Machines.Count);
        Assert.Equal(210, live.Totals.Running + live.Totals.Idle + live.Totals.Stopped + live.Totals.Offline);
        Assert.Contains(live.Totals.ShiftName, new[] { "A", "B", "C" });
    }

    [Fact]
    public async Task Health_endpoint_reports_healthy_in_development()
    {
        using var development = factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));
        using var client = development.CreateClient();

        var response = await client.GetAsync("/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/alive")]
    public async Task Health_checks_answer_the_platform_in_one_word_without_details(string path)
    {
        using var anonymous = factory.CreateAnonymousClient();

        var response = await anonymous.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }
}
