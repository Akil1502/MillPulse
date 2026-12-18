using System.Diagnostics.Metrics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using MillPulse.Core.Live;

namespace MillPulse.Api.Floor;

/// <summary>
/// Pushes floor changes to every connected browser on a fixed interval. About 200 readings arrive each second;
/// each push carries only the machines that changed noticeably, so a browser handles one small message every half
/// second instead of 200.
/// </summary>
public sealed partial class FloorBroadcaster(
    LiveFloorState floor,
    BroadcastStats stats,
    IHubContext<FloorHub, IFloorClient> hub,
    IOptions<RealtimeOptions> options,
    TimeProvider time,
    IMeterFactory meterFactory,
    ILogger<FloorBroadcaster> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var meter = meterFactory.Create("MillPulse.Realtime");
        var pushes = meter.CreateCounter<long>("millpulse.floor.pushes", description: "Floor updates pushed to browsers");
        var machinesPerPush = meter.CreateHistogram<int>("millpulse.floor.push.machines", description: "Changed machines per push");

        using var timer = new PeriodicTimer(options.Value.BroadcastInterval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var changes = floor.CollectChanges();
                var delta = new FloorDeltaDto(changes, floor.Totals());
                // At most one interval: a browser that does not read must not hold up everyone else's next update.
                await hub.Clients.All.FloorDelta(delta).WithPatience(options.Value.BroadcastInterval, time);
                pushes.Add(1);
                machinesPerPush.Record(changes.Count);
                // The size of what went on the wire, measured with the hub's JSON settings (once per push, not per browser).
                stats.Record(changes.Count, JsonSerializer.SerializeToUtf8Bytes(delta, WireJson).Length);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogPushFailed(ex);
            }
        }
    }

    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    [LoggerMessage(Level = LogLevel.Error, Message = "Pushing a floor update failed")]
    private partial void LogPushFailed(Exception exception);
}

/// <summary>What this instance has pushed to its browsers since it started: updates, machines in them, and bytes.</summary>
public sealed class BroadcastStats
{
    private long _updates;
    private long _machines;
    private long _bytes;

    public BroadcastTotals Totals => new(Interlocked.Read(ref _updates), Interlocked.Read(ref _machines), Interlocked.Read(ref _bytes));

    public void Record(int machines, int bytes)
    {
        Interlocked.Increment(ref _updates);
        Interlocked.Add(ref _machines, machines);
        Interlocked.Add(ref _bytes, bytes);
    }
}

public sealed record BroadcastTotals(long Updates, long Machines, long Bytes);
