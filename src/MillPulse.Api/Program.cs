using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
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
using MillPulse.Api.Users;
using MillPulse.Api.Web;
using MillPulse.Core.Alerts;
using MillPulse.Core.Downtime;
using MillPulse.Core.Live;
using MillPulse.Core.Shifts;
using MillPulse.Core.Telemetry;
using MillPulse.Core.Users;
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

// Sign-in: ASP.NET Core Identity with a session cookie. Every endpoint needs a signed-in user unless it says
// otherwise (the fallback policy), and each action needs the permission its role grants (MillPulse.Core.Users).
builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection(AuthOptions.Section));
builder.Services.Configure<GatewayOptions>(builder.Configuration.GetSection(GatewayOptions.Section));
builder.Services
    .AddIdentityCore<User>(options =>
    {
        // Length over composition rules (NIST SP 800-63B): 10 characters, any kind.
        options.Password.RequiredLength = 10;
        options.Password.RequiredUniqueChars = 4;
        options.Password.RequireDigit = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
        options.Lockout.AllowedForNewUsers = true;
        options.User.AllowedUserNameCharacters = "abcdefghijklmnopqrstuvwxyz0123456789._-";
    })
    .AddEntityFrameworkStores<MillDbContext>()
    .AddSignInManager()
    .AddClaimsPrincipalFactory<UserClaimsFactory>();
builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme)
    .AddScheme<AuthenticationSchemeOptions, GatewayKeyHandler>(GatewayKeyHandler.SchemeName, null)
    .AddIdentityCookies();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "millpulse.auth";
    options.Cookie.HttpOnly = true;
    // Not sent on requests started by other sites, which rules out cross-site request forgery.
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromHours(12);
    options.SlidingExpiration = true;
    // An API answers 401 and 403; the web app shows its own sign-in page.
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
});
// Changing someone's role or deactivating them changes their security stamp; sessions check it every minute.
builder.Services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.FromMinutes(1));
// The keys that protect the cookie live in PostgreSQL, so a cookie from one API instance works on every other.
builder.Services.AddDataProtection().SetApplicationName("MillPulse").PersistKeysToDbContext<MillDbContext>();
var authorization = builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
    .AddPolicy(GatewayKeyHandler.SchemeName, policy => policy
        .AddAuthenticationSchemes(GatewayKeyHandler.SchemeName)
        .RequireRole(GatewayKeyHandler.GatewayRole));
foreach (var permission in Enum.GetValues<Permission>())
{
    authorization.AddPolicy(permission.ToString(), policy =>
        policy.RequireRole(Permissions.RolesWith(permission).Select(role => role.ToString())));
}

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
// A shift's replay is about a megabyte of JSON arrays that compress twentyfold. Compression over HTTPS can leak a
// secret that sits in a response body next to text an attacker controls (BREACH). The session lives in a cookie
// header, which is not compressed, and no response body carries a token, so there is nothing to leak.
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
});
builder.Services.Configure<BrotliCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);
// Behind a proxy that ends TLS (Azure Container Apps' ingress), trust its X-Forwarded-For and X-Forwarded-Proto
// headers, so the cookie gets its Secure flag and rate limits see each visitor's own address. Off by default: an app
// that can be reached directly would believe whatever a client wrote in those headers.
var trustProxy = builder.Configuration.GetValue("Proxy:TrustForwardedHeaders", false);
if (trustProxy)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        // The proxy's address is not fixed, and only the proxy can reach the app.
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    });
}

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
    // Slows password guessing from one address; lockout after five failures protects each account.
    var signInsPerMinute = builder.Configuration.GetValue("Auth:SignInsPerMinute", 10);
    options.AddPolicy(AuthEndpoints.RateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = signInsPerMinute, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

await app.InitializeDatabaseAsync();

if (trustProxy)
{
    app.UseForwardedHeaders();
}

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseInstanceHeader();
app.UseSecurityHeaders();
app.UseResponseCompression();
app.UseExceptionHandler();
app.UseStatusCodePages();
// The built Angular app, when it is there (a published API): before authentication, because the page and its
// scripts are the same for everyone; the API behind them checks who is asking.
var webApp = app.UseWebApp();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.MapScalarApiReference(options => options.WithTitle("MillPulse API")).AllowAnonymous();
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
app.MapAuthEndpoints();
app.MapUserEndpoints();
app.MapAuditEndpoints();
app.MapHub<FloorHub>(FloorHub.Path);
if (webApp)
{
    app.MapWebAppFallback();
}

app.Run();

/// <summary>Exposed for WebApplicationFactory in the integration tests.</summary>
public partial class Program;
