using Microsoft.Extensions.Options;
using MillPulse.Api.Data;
using MillPulse.Api.Scaling;
using Npgsql;

namespace MillPulse.Api.Telemetry;

/// <summary>Keeps day partitions created ahead of time and drops ones past the retention period, every hour.</summary>
public sealed partial class PartitionMaintenanceService(
    NpgsqlDataSource dataSource,
    Leadership leadership,
    IOptions<IngestionOptions> options,
    TimeProvider time,
    ILogger<PartitionMaintenanceService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (!leadership.IsLeader)
            {
                continue;
            }

            try
            {
                var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
                var (created, dropped) = await TelemetryTable.MaintainPartitionsAsync(
                    dataSource, today, options.Value.RetentionDays, stoppingToken);
                if (created > 0 || dropped.Count > 0)
                {
                    LogMaintained(created, string.Join(", ", dropped));
                }
            }
            catch (NpgsqlException ex)
            {
                LogFailed(ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Telemetry partitions: created {Created}, dropped [{Dropped}]")]
    private partial void LogMaintained(int created, string dropped);

    [LoggerMessage(Level = LogLevel.Error, Message = "Telemetry partition maintenance failed")]
    private partial void LogFailed(Exception exception);
}
