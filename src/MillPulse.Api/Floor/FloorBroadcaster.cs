using System.Diagnostics.Metrics;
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
                await hub.Clients.All.FloorDelta(new FloorDeltaDto(changes, floor.Totals()));
                pushes.Add(1);
                machinesPerPush.Record(changes.Count);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogPushFailed(ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Pushing a floor update failed")]
    private partial void LogPushFailed(Exception exception);
}
