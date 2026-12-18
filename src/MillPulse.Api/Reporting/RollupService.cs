using Microsoft.Extensions.Options;
using MillPulse.Api.Scaling;

namespace MillPulse.Api.Reporting;

/// <summary>Runs the rollup job on a timer and purges old minute buckets once an hour, on the leader only.</summary>
public sealed partial class RollupService(
    RollupJob job,
    Leadership leadership,
    IOptions<RollupOptions> options,
    TimeProvider time,
    ILogger<RollupService> logger) : BackgroundService
{
    private static readonly TimeSpan PurgeEvery = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var lastPurge = DateTimeOffset.MinValue;
        using var timer = new PeriodicTimer(options.Value.Interval, time);
        do
        {
            if (!leadership.IsLeader)
            {
                continue;
            }

            try
            {
                await job.RunOnceAsync(stoppingToken);
                if (time.GetUtcNow() - lastPurge >= PurgeEvery)
                {
                    await job.PurgeMinutesAsync(stoppingToken);
                    lastPurge = time.GetUtcNow();
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // The next run recomputes from the same watermark, so nothing is lost.
                LogRollupFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rollup run failed; it will be retried on the next tick")]
    private static partial void LogRollupFailed(ILogger logger, Exception exception);
}
