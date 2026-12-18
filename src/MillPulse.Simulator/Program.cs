using MillPulse.Core.Telemetry;
using MillPulse.Simulator;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();

builder.Services.Configure<MqttOptions>(builder.Configuration.GetSection(MqttOptions.Section));
builder.Services.Configure<SimulatorOptions>(builder.Configuration.GetSection(SimulatorOptions.Section));
builder.Services.AddSingleton(TimeProvider.System);

// "https+http://api" is resolved by Aspire service discovery; outside Aspire, set Simulator:ApiBaseAddress.
builder.Services.AddHttpClient<MachineCatalogClient>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Simulator:ApiBaseAddress"] ?? "https+http://api");
    // The API lets only the machine gateway read the machine list, and knows it by this key.
    if (builder.Configuration["Simulator:GatewayKey"] is { Length: > 0 } key)
    {
        client.DefaultRequestHeaders.Add("X-Gateway-Key", key);
    }
});

builder.Services.AddHostedService<SimulationWorker>();

builder.Build().Run();
