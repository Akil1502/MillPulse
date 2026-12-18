using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authentication;
using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MillPulse.Api.Scaling;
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

    public FakeChangeNotifier Changes { get; } = new();

    public const string GatewayKey = "test-gateway-key";

    /// <summary>Clients act as the demo manager unless a test says otherwise.</summary>
    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.DefaultRequestHeaders.Add(TestAuthHandler.Header, nameof(Core.Users.Role.Manager));
    }

    /// <summary>A client with no test sign-in: it signs in for real, keeping the session cookie.</summary>
    public HttpClient CreateAnonymousClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Remove(TestAuthHandler.Header);
        return client;
    }

    /// <summary>A client signed in as the demo account of a role.</summary>
    public HttpClient CreateClient(Core.Users.Role role)
    {
        var client = CreateAnonymousClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.Header, role.ToString());
        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:millpulse", ConnectionString);
        builder.UseSetting("Mqtt:Enabled", "false");
        // Tests run the rollup job themselves, on their own time ranges.
        builder.UseSetting("Rollup:Enabled", "false");
        builder.UseSetting("Alerts:Enabled", "false");
        // One test host is always the leader; the election itself is tested on its own.
        builder.UseSetting("Leadership:Enabled", "false");
        builder.UseSetting("Instance:Name", "test-api");
        builder.UseSetting("Auth:Demo", "true");
        builder.UseSetting("Auth:SignInsPerMinute", "1000");
        builder.UseSetting("Gateway:Key", GatewayKey);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISimulatorCommandSender>();
            services.AddSingleton<ISimulatorCommandSender>(Simulator);
            services.RemoveAll<IChangeNotifier>();
            services.AddSingleton<IChangeNotifier>(Changes);

            // Requests with X-Test-Role are signed in as that role's demo account; the rest use the real cookie.
            services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, null)
                .AddPolicyScheme(TestAuthHandler.ForwardingScheme, null, options => options.ForwardDefaultSelector = context =>
                    context.Request.Headers.ContainsKey(TestAuthHandler.Header)
                        ? TestAuthHandler.SchemeName
                        : IdentityConstants.ApplicationScheme);
            services.Configure<AuthenticationOptions>(options => options.DefaultScheme = TestAuthHandler.ForwardingScheme);
            // Check sessions against the security stamp on every request, so deactivating someone shows at once.
            services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero);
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

public sealed class FakeChangeNotifier : IChangeNotifier
{
    public ConcurrentQueue<string> Published { get; } = new();

    public Task PublishAsync(string topic, CancellationToken cancellationToken)
    {
        Published.Enqueue(topic);
        return Task.CompletedTask;
    }
}

/// <summary>All API tests share one database, so they run one class at a time.</summary>
[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}
