using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MillPulse.Api.Data;
using MillPulse.Api.Floor;
using MillPulse.Api.Plant;
using MillPulse.Api.Scenarios;
using MillPulse.Api.Telemetry;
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

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(sp => new ShiftCalendar(
    TimeZoneInfo.FindSystemTimeZoneById(sp.GetRequiredService<IOptions<PlantOptions>>().Value.TimeZone)));
builder.Services.AddSingleton<LiveFloorState>(sp => new LiveFloorState(
    sp.GetRequiredService<ShiftCalendar>(), sp.GetRequiredService<TimeProvider>()));

// Ingestion: MQTT -> live state + bounded queue -> batched COPY into PostgreSQL.
builder.Services.AddSingleton<TelemetryPipeline>();
builder.Services.AddHostedService<TelemetryBatchWriter>();
builder.Services.AddHostedService<PartitionMaintenanceService>();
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
builder.Services.AddHostedService<FloorBroadcaster>();

builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(enumsAsCamelCaseStrings));
builder.Services.AddOpenApi();
builder.Services.AddValidation();
builder.Services.AddProblemDetails();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(ScenarioEndpoints.RateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

await app.InitializeDatabaseAsync();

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
app.MapHub<FloorHub>(FloorHub.Path);

app.Run();

/// <summary>Exposed for WebApplicationFactory in the integration tests.</summary>
public partial class Program;
