using MillPulse.Cache;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddHostedService<CacheServerService>();

builder.Build().Run();
