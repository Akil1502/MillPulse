using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MillPulse.Api.Data;
using MillPulse.Api.Downtime;
using MillPulse.Api.Floor;
using MillPulse.Api.Maintenance;
using MillPulse.Api.Plant;
using MillPulse.Api.Replay;
using MillPulse.Api.Reporting;
using MillPulse.Api.Scaling;
using MillPulse.Api.Scenarios;
using MillPulse.Api.Telemetry;
using MillPulse.Core.Alerts;
using MillPulse.Core.Downtime;
using MillPulse.Core.Live;
using MillPulse.Core.Shifts;
using MillPulse.Core.Telemetry;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// PostgreSQL: EF Core for master data, a raw NpgsqlDataSource for COPY and time-series SQL.
builder.AddNpgsqlDbContext<MillDbContext>("millpulse",
    configureDbContextOptions: options => options.UseSnakeCaseNamingConvention());
builder.AddNpgsqlDataSource("millpulse");

builder.Services.Configure<PlantOptions>(builder.Configuration.GetSection(PlantOptions.Section));
builder.Services.Configure<MqttOptions>(builder.Configuration.GetSection(MqttOptions.Section));
builder.Services.Configure<IngestionOptions>(builder.Configuration.GetSection(IngestionOptions.Section));
builder.Services.Configure<RealtimeOptions>(builder.Configuration.GetSection(RealtimeOptions.Section));
builder.Services.Configure<RollupOptions>(builder.Configuration.GetSection(RollupOptions.Section));
builder.Services.Configure<DowntimeOptions>(builder.Configuration.GetSection(DowntimeOptions.Section));
builder.Services.Configure<AlertOptions>(builder.Configuration.GetSection(AlertOptions.Section));
builder.Services.Configure<LeadershipOptions>(builder.Configuration.GetSection(LeadershipOptions.Section));

builder.Services.AddSingleton(TimeProvider.System);

// Scaling out: every instance serves its own browsers from its own live view; one leader, chosen with a PostgreSQL
// advisory lock, stores data and runs the jobs; Redis (if configured) tells instances about changes.
builder.Services.AddSingleton<InstanceInfo>();
builder.Services.AddSingleton<ConnectionCounter>();
builder.Services.AddSingleton<Leadership>();
builder.Services.AddHostedService<LeaderElection>();
if (!string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("redis")))
{
    builder.AddRedisClient("redis", configureOptions: options => options.AbortOnConnectFail = false);
    builder.Services.AddSingleton<IChangeNotifier, RedisChangeNotifier>();
}
else
{
    builder.Services.AddSingleton<IChangeNotifier, NoChangeNotifier>();
}

builder.Services.AddHostedService<ChangeListener>();
builder.Services.AddSingleton(sp => new ShiftCalendar(
    TimeZoneInfo.FindSystemTimeZoneById(sp.GetRequiredService<IOptions<PlantOptions>>().Value.TimeZone)));
builder.Services.AddSingleton<LiveFloorState>(sp => new LiveFloorState(
    sp.GetRequiredService<ShiftCalendar>(), sp.GetRequiredService<TimeProvider>()));

// Ingestion: MQTT -> live state + bounded queue -> batched COPY into PostgreSQL.
builder.Services.AddSingleton<TelemetryPipeline>();
builder.Services.AddSingleton<ILeaderBuffer>(sp => sp.GetRequiredService<TelemetryPipeline>());
builder.Services.AddHostedService<TelemetryBatchWriter>();
builder.Services.AddHostedService<PartitionMaintenanceService>();

// Downtime: stops detected on the ingestion path, written to downtime_events in the background.
builder.Services.AddSingleton<StopTracker>();
builder.Services.AddSingleton<DowntimeRecorder>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DowntimeRecorder>());

// Reporting: raw telemetry rolled up into minute and shift counters.
builder.Services.AddSingleton<RollupJob>();
builder.Services.AddScoped<ShiftReportService>();
builder.Services.AddScoped<ReplayService>();
if (builder.Configuration.GetValue($"{RollupOptions.Section}:{nameof(RollupOptions.Enabled)}", true))
{
    builder.Services.AddHostedService<RollupService>();
}

// Alerts: rules evaluated against the live floor every few seconds, open alerts pushed to browsers.
builder.Services.AddSingleton(new AlertEngine());
builder.Services.AddSingleton<AlertFeed>();
builder.Services.AddSingleton<AlertService>();
if (builder.Configuration.GetValue($"{AlertOptions.Section}:{nameof(AlertOptions.Enabled)}", true))
{
    builder.Services.AddHostedService(sp => sp.GetRequiredService<AlertService>());
}

if (builder.Configuration.GetValue($"{MqttOptions.Section}:{nameof(MqttOptions.Enabled)}", true))
{
    builder.Services.AddSingleton<MqttBridge>();
    builder.Services.AddHostedService(sp => sp.GetRequiredService<MqttBridge>());
    builder.Services.AddSingleton<ISimulatorCommandSender>(sp => sp.GetRequiredService<MqttBridge>());
    builder.Services.AddHealthChecks().AddCheck<MqttBridge>("mqtt");
}
else
{
    builder.Services.AddSingleton<ISimulatorCommandSender, DisabledCommandSender>();
}

// Real time: SignalR hub plus a broadcaster that pushes only what changed.
var enumsAsCamelCaseStrings = new JsonStringEnumConverter(JsonNamingPolicy.CamelCase);
builder.Services.AddSignalR()
    .AddJsonProtocol(options => options.PayloadSerializerOptions.Converters.Add(enumsAsCamelCaseStrings));
builder.Services.AddSingleton<BroadcastStats>();
builder.Services.AddHostedService<FloorBroadcaster>();

builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(enumsAsCamelCaseStrings));
// A shift's replay is about a megabyte of JSON arrays that compress twentyfold. The API returns no secrets (no
// tokens or session data in response bodies), so compressing over HTTPS exposes nothing; revisit with sign-in.
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
});
builder.Services.Configure<BrotliCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);
builder.Services.AddOpenApi();
builder.Services.AddValidation();
builder.Services.AddProblemDetails();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(ScenarioEndpoints.RateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy(DowntimeEndpoints.RateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

await app.InitializeDatabaseAsync();

app.UseInstanceHeader();
app.UseResponseCompression();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRateLimiter();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference(options => options.WithTitle("MillPulse API"));
}

app.MapDefaultEndpoints();
app.MapFloorEndpoints();
app.MapScenarioEndpoints();
app.MapReportEndpoints();
app.MapDowntimeEndpoints();
app.MapAlertEndpoints();
app.MapWorkOrderEndpoints();
app.MapReliabilityEndpoints();
app.MapReplayEndpoints();
app.MapDiagnosticsEndpoints();
app.MapHub<FloorHub>(FloorHub.Path);

app.Run();

/// <summary>Exposed for WebApplicationFactory in the integration tests.</summary>
public partial class Program;
