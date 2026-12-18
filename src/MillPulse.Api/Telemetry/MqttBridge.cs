using System.Text.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using MillPulse.Api.Downtime;
using MillPulse.Core.Alerts;
using MillPulse.Core.Downtime;
using MillPulse.Core.Live;
using MillPulse.Core.Telemetry;
using MQTTnet;
using MQTTnet.Protocol;

namespace MillPulse.Api.Telemetry;

/// <summary>
/// The API's single MQTT connection. It subscribes to every machine's telemetry, updates the live floor state at
/// once (so the floor map is never held up by the database), detects stops, and queues the reading for storage. It also publishes
/// demo commands to the simulator. Reconnects automatically if the broker restarts.
/// </summary>
public sealed partial class MqttBridge(
    IOptions<MqttOptions> options,
    TelemetryPipeline pipeline,
    LiveFloorState floor,
    StopTracker stops,
    DowntimeRecorder downtime,
    AlertEngine alerts,
    ILogger<MqttBridge> logger) : BackgroundService, ISimulatorCommandSender, IHealthCheck
{
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(2);

    private readonly MqttClientFactory _factory = new();
    private IMqttClient? _client;

    public bool IsConnected => _client?.IsConnected == true;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var client = _factory.CreateMqttClient();
        client.ApplicationMessageReceivedAsync += OnMessageReceived;
        _client = client;

        var connectOptions = _factory.CreateClientOptionsBuilder()
            .WithTcpServer(options.Value.Host, options.Value.Port)
            .WithClientId($"millpulse-api-{Environment.MachineName}-{Environment.ProcessId}")
            .WithCleanSession()
            .Build();

        var failureLogged = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            if (!client.IsConnected)
            {
                try
                {
                    await client.ConnectAsync(connectOptions, stoppingToken);
                    await client.SubscribeAsync(
                        _factory.CreateSubscribeOptionsBuilder()
                            .WithTopicFilter(MqttTopics.AllTelemetry, MqttQualityOfServiceLevel.AtMostOnce)
                            .Build(),
                        stoppingToken);
                    failureLogged = false;
                    LogConnected(options.Value.Host, options.Value.Port);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    if (!failureLogged)
                    {
                        LogConnectFailed(options.Value.Host, options.Value.Port, ex.Message);
                        failureLogged = true;
                    }
                }
            }

            try
            {
                await Task.Delay(ReconnectDelay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        await client.TryDisconnectAsync();
    }

    public async Task<bool> SendAsync(SimulatorCommand command, CancellationToken cancellationToken)
    {
        if (_client is not { IsConnected: true } client)
        {
            return false;
        }

        var message = new MqttApplicationMessageBuilder()
            .WithTopic(MqttTopics.SimulatorCommands)
            .WithPayload(JsonSerializer.SerializeToUtf8Bytes(command, MillPulseJsonContext.Default.SimulatorCommand))
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .Build();
        var result = await client.PublishAsync(message, cancellationToken);
        return result.IsSuccess;
    }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(IsConnected
            ? HealthCheckResult.Healthy("Connected to the MQTT broker.")
            : HealthCheckResult.Degraded("Not connected to the MQTT broker; retrying."));

    private Task OnMessageReceived(MqttApplicationMessageReceivedEventArgs e)
    {
        TelemetryMessage? message;
        try
        {
            var reader = new Utf8JsonReader(e.ApplicationMessage.Payload);
            message = JsonSerializer.Deserialize(ref reader, MillPulseJsonContext.Default.TelemetryMessage);
        }
        catch (JsonException)
        {
            message = null;
        }

        if (message is null)
        {
            pipeline.RecordRejected("malformed");
        }
        else if (!floor.Apply(message))
        {
            pipeline.RecordRejected("unknown_machine");
        }
        else
        {
            foreach (var transition in stops.Observe(message))
            {
                downtime.Post(transition);
                alerts.ObserveStop(transition);
            }

            pipeline.Enqueue(message);
        }

        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Connected to MQTT broker {Host}:{Port}, subscribed to telemetry")]
    private partial void LogConnected(string host, int port);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cannot reach MQTT broker {Host}:{Port} ({Reason}); retrying")]
    private partial void LogConnectFailed(string host, int port, string reason);
}
