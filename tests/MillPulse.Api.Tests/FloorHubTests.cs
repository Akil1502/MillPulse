using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using MillPulse.Api.Floor;
using MillPulse.Core.Floor;
using MillPulse.Core.Live;
using MillPulse.Core.Telemetry;

namespace MillPulse.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class FloorHubTests(ApiFactory factory) : IAsyncDisposable
{
    private HubConnection? _connection;

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }
    }

    private async Task<HubConnection> ConnectAsync()
    {
        var server = factory.Server;
        _connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, FloorHub.Path), options =>
            {
                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.Headers[TestAuthHandler.Header] = "Manager";
            })
            .AddJsonProtocol(options =>
                options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)))
            .Build();
        await _connection.StartAsync(TestContext.Current.CancellationToken);
        return _connection;
    }

    [Fact]
    public async Task New_clients_get_a_snapshot_of_the_whole_floor()
    {
        var connection = await ConnectAsync();

        var snapshot = await connection.InvokeAsync<FloorSnapshotDto>("GetSnapshot", TestContext.Current.CancellationToken);
        Assert.Equal("test-api", snapshot.ServedBy);

        Assert.Equal(210, snapshot.Machines.Count);
    }

    [Fact]
    public async Task A_machine_that_breaks_down_is_pushed_to_clients_within_a_second()
    {
        var connection = await ConnectAsync();
        var floor = factory.Services.GetRequiredService<LiveFloorState>();
        var machine = floor.Snapshot()[0];
        var received = new TaskCompletionSource<MachineSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<FloorDeltaDto>("FloorDelta", delta =>
        {
            var change = delta.Machines.FirstOrDefault(m => m.Id == machine.Id && m.State == MachineState.Stopped);
            if (change is not null)
            {
                received.TrySetResult(change);
            }
        });

        floor.Apply(new TelemetryMessage(machine.Id, DateTimeOffset.UtcNow, MachineState.Stopped, StopCode.Electrical, 0, 0, 0, 40, 55));

        var pushed = await received.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(StopCode.Electrical, pushed.StopCode);
    }

    [Fact]
    public async Task A_broadcast_waits_for_slow_browsers_only_as_long_as_its_patience()
    {
        var neverRead = new TaskCompletionSource();
        var started = System.Diagnostics.Stopwatch.StartNew();

        await neverRead.Task.WithPatience(TimeSpan.FromMilliseconds(200), TimeProvider.System);

        Assert.InRange(started.ElapsedMilliseconds, 150, 2_000);
        neverRead.SetException(new IOException("The slow connection was closed."));
        await Task.Delay(50, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_broadcast_that_completes_in_time_reports_its_own_failure()
    {
        var failed = Task.FromException(new InvalidOperationException("Serialisation failed."));

        await Assert.ThrowsAsync<InvalidOperationException>(() => failed.WithPatience(TimeSpan.FromSeconds(1), TimeProvider.System));
    }
}
