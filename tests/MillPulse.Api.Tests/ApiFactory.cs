using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MillPulse.Api.Telemetry;
using MillPulse.Core.Telemetry;

namespace MillPulse.Api.Tests;

/// <summary>
/// Runs the real API in memory against the <c>millpulse_test</c> database of the dev PostgreSQL server
/// (start it with <c>node tools/devdb/devdb.mjs start</c>). MQTT is switched off and the simulator is faked.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string DefaultConnectionString =
        "Host=localhost;Port=5434;Database=millpulse_test;Username=postgres;Password=postgres";

    public static string ConnectionString =>
        Environment.GetEnvironmentVariable("MILLPULSE_TEST_DB") ?? DefaultConnectionString;

    public FakeCommandSender Simulator { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:millpulse", ConnectionString);
        builder.UseSetting("Mqtt:Enabled", "false");
        // Tests run the rollup job themselves, on their own time ranges.
        builder.UseSetting("Rollup:Enabled", "false");
        builder.UseSetting("Alerts:Enabled", "false");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISimulatorCommandSender>();
            services.AddSingleton<ISimulatorCommandSender>(Simulator);
        });
    }
}

public sealed class FakeCommandSender : ISimulatorCommandSender
{
    public bool Connected { get; set; } = true;

    public ConcurrentQueue<SimulatorCommand> Sent { get; } = new();

    public Task<bool> SendAsync(SimulatorCommand command, CancellationToken cancellationToken)
    {
        if (Connected)
        {
            Sent.Enqueue(command);
        }

        return Task.FromResult(Connected);
    }
}

/// <summary>All API tests share one database, so they run one class at a time.</summary>
[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}
