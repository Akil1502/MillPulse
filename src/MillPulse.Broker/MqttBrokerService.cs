using System.Diagnostics.Metrics;
using System.Net;
using MQTTnet.Server;

namespace MillPulse.Broker;

/// <summary>
/// Runs an MQTT broker in-process, so the whole system starts without Docker. It listens on loopback by default;
/// set Mqtt:BindAddress to 0.0.0.0 to accept other machines (for example inside a container).
/// </summary>
public sealed partial class MqttBrokerService(IConfiguration configuration, ILogger<MqttBrokerService> logger)
    : IHostedService, IDisposable
{
    private static readonly Meter Meter = new("MillPulse.Broker");
    private readonly MqttServerFactory _factory = new();
    private MqttServer? _server;
    private int _connectedClients;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var port = configuration.GetValue("Mqtt:Port", 1883);
        var bindAddress = IPAddress.Parse(configuration["Mqtt:BindAddress"] ?? "127.0.0.1");

        var builder = _factory.CreateServerOptionsBuilder()
            .WithDefaultEndpoint()
            .WithDefaultEndpointPort(port)
            .WithDefaultEndpointBoundIPAddress(bindAddress);
        if (IPAddress.IsLoopback(bindAddress))
        {
            builder.WithDefaultEndpointBoundIPV6Address(IPAddress.IPv6Loopback);
        }

        _server = _factory.CreateMqttServer(builder.Build());
        _server.ClientConnectedAsync += e =>
        {
            Interlocked.Increment(ref _connectedClients);
            LogClientConnected(e.ClientId);
            return Task.CompletedTask;
        };
        _server.ClientDisconnectedAsync += e =>
        {
            Interlocked.Decrement(ref _connectedClients);
            LogClientDisconnected(e.ClientId);
            return Task.CompletedTask;
        };

        Meter.CreateObservableGauge("millpulse.broker.clients", () => Volatile.Read(ref _connectedClients),
            description: "MQTT clients currently connected");

        await _server.StartAsync();
        LogStarted(bindAddress, port);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_server is { IsStarted: true })
        {
            await _server.StopAsync(_factory.CreateMqttServerStopOptionsBuilder().Build());
        }
    }

    public void Dispose() => _server?.Dispose();

    [LoggerMessage(Level = LogLevel.Information, Message = "MQTT broker listening on {Address}:{Port}")]
    private partial void LogStarted(IPAddress address, int port);

    [LoggerMessage(Level = LogLevel.Information, Message = "MQTT client {ClientId} connected")]
    private partial void LogClientConnected(string clientId);

    [LoggerMessage(Level = LogLevel.Information, Message = "MQTT client {ClientId} disconnected")]
    private partial void LogClientDisconnected(string clientId);
}
