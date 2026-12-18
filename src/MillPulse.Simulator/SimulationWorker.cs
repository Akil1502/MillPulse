using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Microsoft.Extensions.Options;
using MillPulse.Core.Simulation;
using MillPulse.Core.Telemetry;
using MQTTnet;
using MQTTnet.Protocol;

namespace MillPulse.Simulator;

/// <summary>
/// Steps every simulated machine once per tick and publishes its reading to MQTT. Demo scenarios (a power cut,
/// restoring power) arrive on a command topic and are applied between ticks, so the floor is only touched by
/// this loop.
/// </summary>
public sealed partial class SimulationWorker(
    MachineCatalogClient catalog,
    IOptions<MqttOptions> mqttOptions,
    IOptions<SimulatorOptions> simulatorOptions,
    TimeProvider time,
    ILogger<SimulationWorker> logger) : BackgroundService
{
    private static readonly Meter Meter = new("MillPulse.Simulator");
    private static readonly Counter<long> Published =
        Meter.CreateCounter<long>("millpulse.simulator.published", description: "Telemetry readings published");

    private readonly ConcurrentQueue<SimulatorCommand> _commands = new();
    private bool _connectFailureLogged;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var options = simulatorOptions.Value;
        var machines = await LoadMachinesAsync(stoppingToken);
        var floor = new SimulatedFloor(machines, options.Seed);
        LogFloorLoaded(floor.MachineCount, options.Seed);

        var factory = new MqttClientFactory();
        using var client = factory.CreateMqttClient();
        client.ApplicationMessageReceivedAsync += OnCommandReceived;
        var connectOptions = factory.CreateClientOptionsBuilder()
            .WithTcpServer(mqttOptions.Value.Host, mqttOptions.Value.Port)
            .WithClientId($"millpulse-simulator-{Environment.ProcessId}")
            .WithCleanSession()
            .Build();

        using var timer = new PeriodicTimer(options.TickInterval, time);
        var last = time.GetUtcNow();
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (!client.IsConnected)
            {
                await TryConnectAsync(factory, client, connectOptions, stoppingToken);
            }

            while (_commands.TryDequeue(out var command))
            {
                var affected = floor.Apply(command);
                LogCommandApplied(command.Type, command.SectionCode ?? (command.MachineId > 0 ? $"machine {command.MachineId}" : "all"), affected);
            }

            var now = time.GetUtcNow();
            var elapsed = now - last;
            last = now;
            var readings = floor.Step(now, elapsed > TimeSpan.FromSeconds(5) ? options.TickInterval : elapsed);

            if (client.IsConnected)
            {
                await PublishAsync(client, readings, stoppingToken);
            }
        }
    }

    private async Task<IReadOnlyList<SimulatedMachine>> LoadMachinesAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                var machines = await catalog.GetMachinesAsync(cancellationToken);
                if (machines.Count > 0)
                {
                    return machines;
                }

                LogNoMachines();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                LogCatalogUnavailable(ex.Message);
            }

            await Task.Delay(TimeSpan.FromSeconds(3), time, cancellationToken);
        }
    }

    private async Task TryConnectAsync(
        MqttClientFactory factory, IMqttClient client, MqttClientOptions options, CancellationToken cancellationToken)
    {
        try
        {
            await client.ConnectAsync(options, cancellationToken);
            await client.SubscribeAsync(
                factory.CreateSubscribeOptionsBuilder()
                    .WithTopicFilter(MqttTopics.SimulatorCommands, MqttQualityOfServiceLevel.AtLeastOnce)
                    .Build(),
                cancellationToken);
            _connectFailureLogged = false;
            LogConnected($"{mqttOptions.Value.Host}:{mqttOptions.Value.Port}");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Retried on the next tick; log once per outage, not once a second.
            if (!_connectFailureLogged)
            {
                LogConnectFailed(ex.Message);
                _connectFailureLogged = true;
            }
        }
    }

    private async Task PublishAsync(IMqttClient client, IReadOnlyList<TopicReading> readings, CancellationToken cancellationToken)
    {
        var sent = 0;
        try
        {
            foreach (var reading in readings)
            {
                var payload = JsonSerializer.SerializeToUtf8Bytes(reading.Message, MillPulseJsonContext.Default.TelemetryMessage);
                var message = new MqttApplicationMessageBuilder()
                    .WithTopic(reading.Topic)
                    .WithPayload(payload)
                    .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtMostOnce)
                    .Build();
                await client.PublishAsync(message, cancellationToken);
                sent++;
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogPublishFailed(ex.Message);
        }
        finally
        {
            Published.Add(sent);
        }
    }

    private Task OnCommandReceived(MqttApplicationMessageReceivedEventArgs e)
    {
        try
        {
            var reader = new Utf8JsonReader(e.ApplicationMessage.Payload);
            var command = JsonSerializer.Deserialize(ref reader, MillPulseJsonContext.Default.SimulatorCommand);
            if (command is not null)
            {
                _commands.Enqueue(command);
            }
        }
        catch (JsonException ex)
        {
            LogBadCommand(ex.Message);
        }

        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Simulating {Count} machines (seed {Seed})")]
    private partial void LogFloorLoaded(int count, int seed);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The API returned no machines yet; retrying")]
    private partial void LogNoMachines();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Machine catalog unavailable ({Reason}); retrying")]
    private partial void LogCatalogUnavailable(string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Connected to MQTT broker {Broker}")]
    private partial void LogConnected(string broker);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cannot reach the MQTT broker ({Reason}); retrying every tick")]
    private partial void LogConnectFailed(string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Publishing telemetry failed: {Reason}")]
    private partial void LogPublishFailed(string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Applied {Command} to {Target}: {Affected} machines affected")]
    private partial void LogCommandApplied(SimulatorCommandType command, string target, int affected);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ignored a malformed simulator command: {Reason}")]
    private partial void LogBadCommand(string reason);
}
