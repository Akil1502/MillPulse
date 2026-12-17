using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

// Starts the whole system with one command: dotnet run --project src/MillPulse.AppHost
//
//   postgres   local PostgreSQL 18 from tools/devdb (no Docker needed)
//   broker     MQTT broker the machines publish to
//   api        ASP.NET Core: ingestion, live floor state, SignalR hub, REST API
//   simulator  ~200 simulated machines publishing telemetry every second
//   web        Angular app (live floor map)
//
// The Aspire dashboard shows every resource's logs, traces and metrics.


var builder = DistributedApplication.CreateBuilder(args);
var repoRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));

// To use your own PostgreSQL instead, set ConnectionStrings:millpulse and MillPulse:UseDevDatabase=false
// (for example with `dotnet user-secrets` in this project).
var database = builder.AddConnectionString("millpulse");
IResourceBuilder<ExecutableResource>? devDatabase = null;
if (builder.Configuration.GetValue("MillPulse:UseDevDatabase", true))
{
    var connectionString = builder.Configuration.GetConnectionString("millpulse")
        ?? throw new InvalidOperationException("ConnectionStrings:millpulse is missing from the AppHost configuration.");
    builder.Services.AddHealthChecks().AddNpgSql(connectionString, name: "postgres-ready");

    devDatabase = builder
        .AddExecutable("postgres", "node", Path.Combine(repoRoot, "tools", "devdb"), "devdb.mjs", "serve")
        .WithHealthCheck("postgres-ready");
}

var broker = builder.AddDotnetProject("broker", ProjectPath("MillPulse.Broker"))
    .WithEndpoint(name: "mqtt", scheme: "tcp", port: 1883, isProxied: false, env: "Mqtt__Port");
var mqttPort = broker.GetEndpoint("mqtt").Property(EndpointProperty.Port);

var api = builder.AddDotnetProject("api", ProjectPath("MillPulse.Api"))
    .WithReference(database)
    .WithEnvironment("Mqtt__Port", mqttPort)
    .WaitFor(broker)
    .WithHttpHealthCheck("/health");
if (devDatabase is not null)
{
    api.WaitFor(devDatabase);
}

builder.AddDotnetProject("simulator", ProjectPath("MillPulse.Simulator"))
    .WithReference(api)
    .WithEnvironment("Mqtt__Port", mqttPort)
    .WaitFor(api);

builder.AddJavaScriptApp("web", Path.Combine(repoRoot, "web"), "start")
    .WithHttpEndpoint(env: "PORT")
    .WithExternalHttpEndpoints()
    .WithReference(api)
    .WaitFor(api);

builder.Build().Run();

string ProjectPath(string name) => Path.Combine(repoRoot, "src", name, $"{name}.csproj");
