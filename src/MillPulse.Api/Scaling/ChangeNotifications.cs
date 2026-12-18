using System.Threading.Channels;
using MillPulse.Api.Data;
using MillPulse.Api.Maintenance;
using StackExchange.Redis;

namespace MillPulse.Api.Scaling;

/// <summary>
/// Tells the other API instances that something they show has changed, so they refresh it for their own browsers.
/// Only notifications travel this way; the data itself is read from PostgreSQL.
/// </summary>
public interface IChangeNotifier
{
    Task PublishAsync(string topic, CancellationToken cancellationToken);
}

public static class ChangeTopics
{
    public const string Alerts = "alerts";
}

/// <summary>Publishes notifications on a Redis channel; a lost notification is covered by the periodic refresh.</summary>
public sealed partial class RedisChangeNotifier(
    IConnectionMultiplexer redis, InstanceInfo instance, ILogger<RedisChangeNotifier> logger) : IChangeNotifier
{
    public static readonly RedisChannel Channel = RedisChannel.Literal("millpulse:changes");

    public async Task PublishAsync(string topic, CancellationToken cancellationToken)
    {
        try
        {
            await redis.GetSubscriber().PublishAsync(Channel, $"{topic}|{instance.Name}");
        }
        catch (RedisException ex)
        {
            LogNotSent(logger, topic, ex.Message);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not tell other instances about a change to {Topic} ({Reason}); they will catch up on their next refresh")]
    private static partial void LogNotSent(ILogger logger, string topic, string reason);
}

/// <summary>For a single instance: nobody else to tell.</summary>
public sealed class NoChangeNotifier : IChangeNotifier
{
    public Task PublishAsync(string topic, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// Keeps this instance's view of the open alerts current: on a notification from another instance, and every
/// 15 seconds in case a notification was lost (or Redis is not there at all).
/// </summary>
public sealed partial class ChangeListener(
    AlertFeed feed,
    IServiceScopeFactory scopes,
    InstanceInfo instance,
    TimeProvider time,
    ILogger<ChangeListener> logger,
    IConnectionMultiplexer? redis = null) : BackgroundService
{
    public static readonly TimeSpan RefreshEvery = TimeSpan.FromSeconds(15);

    private readonly Channel<string> _topics = System.Threading.Channels.Channel.CreateBounded<string>(
        new BoundedChannelOptions(16) { FullMode = BoundedChannelFullMode.DropOldest });

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (redis is not null)
        {
            await redis.GetSubscriber().SubscribeAsync(RedisChangeNotifier.Channel, (_, message) =>
            {
                var parts = message.ToString().Split('|', 2);
                if (parts.Length == 2 && parts[1] != instance.Name)
                {
                    _topics.Writer.TryWrite(parts[0]);
                }
            });
        }

        using var timer = new PeriodicTimer(RefreshEvery, time);
        var tick = timer.WaitForNextTickAsync(stoppingToken).AsTask();
        while (!stoppingToken.IsCancellationRequested)
        {
            var read = _topics.Reader.WaitToReadAsync(stoppingToken).AsTask();
            var done = await Task.WhenAny(tick, read);
            if (done == tick)
            {
                if (!await tick)
                {
                    return;
                }

                tick = timer.WaitForNextTickAsync(stoppingToken).AsTask();
            }
            else
            {
                while (_topics.Reader.TryRead(out _))
                {
                }
            }

            await RefreshAsync(stoppingToken);
        }
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await feed.RefreshLocalAsync(scope.ServiceProvider.GetRequiredService<MillDbContext>(), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogRefreshFailed(logger, ex.Message);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Refreshing the open alerts failed ({Reason}); trying again shortly")]
    private static partial void LogRefreshFailed(ILogger logger, string reason);
}
