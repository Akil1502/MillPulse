using MillPulse.Broker;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddHostedService<MqttBrokerService>();

builder.Build().Run();
