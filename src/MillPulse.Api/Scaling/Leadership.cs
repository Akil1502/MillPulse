using System.Net.Sockets;
using Microsoft.Extensions.Options;
using Npgsql;

namespace MillPulse.Api.Scaling;

public sealed class LeadershipOptions
{
    public const string Section = "Leadership";

    /// <summary>When false this instance is always the leader: for a single instance, and for tests.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>How often a follower tries to take the lock, and a leader checks it still holds it.</summary>
    public TimeSpan CheckInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long a leader that lost its connection keeps queueing readings before it gives up the lead.</summary>
    public TimeSpan UncertainFor { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How often a leader that lost its connection tries to take the lock back: more often than followers try, so
    /// after a database restart it usually gets it back.
    /// </summary>
    public TimeSpan UncertainRetry { get; init; } = TimeSpan.FromSeconds(1);
}

public enum LeaderState
{
    Follower,
    Leader,
    /// <summary>Was the leader but lost its connection: keeps queueing readings until it knows who leads.</summary>
    Uncertain,
}

/// <summary>Readings an instance can re-write when it becomes the leader.</summary>
public interface ILeaderBuffer
{
    /// <summary>Queues the last seconds of readings for storage again; returns how many.</summary>
    int RequeueRecent();
}

/// <summary>
/// Whether this instance is the leader: the one instance that stores readings and stop events and runs the
/// background jobs (rollups, partitions, alert rules). Every instance serves browsers either way.
/// </summary>
public sealed class Leadership
{
    private volatile LeaderState _state = LeaderState.Follower;

    public LeaderState State => _state;

    public bool IsLeader => _state == LeaderState.Leader;

    /// <summary>Whether to queue readings for storage: as the leader, and while unsure whether still the leader.</summary>
    public bool MayStore => _state != LeaderState.Follower;

    public DateTimeOffset? Since { get; private set; }

    /// <summary>Raised with true when this instance becomes the leader and false when it stops being one.</summary>
    public event Action<bool>? Changed;

    internal void Set(LeaderState state, DateTimeOffset now)
    {
        var previous = _state;
        if (previous == state)
        {
            return;
        }

        Since = state == LeaderState.Leader ? now : null;
        _state = state;
        if ((previous == LeaderState.Leader) != (state == LeaderState.Leader))
        {
            Changed?.Invoke(state == LeaderState.Leader);
        }
    }
}

/// <summary>
/// Elects the leader with a PostgreSQL advisory lock held on a dedicated connection. The database is the one thing
/// every instance already shares, and PostgreSQL releases the lock itself if the leader's process or connection
/// dies, so another instance takes over within one check interval.
/// <para>
/// Correctness does not depend on there being exactly one writer: readings are stored idempotently (one row per
/// machine per second). So a new leader re-writes the last seconds it heard, which covers whatever a leader that
/// died had not stored yet; and a leader that loses its connection keeps queueing and writes its backlog when the
/// database is back, whether or not it is still the leader.
/// </para>
/// </summary>
public sealed partial class LeaderElection(
    Leadership leadership,
    ILeaderBuffer buffer,
    IConfiguration configuration,
    IOptions<LeadershipOptions> options,
    TimeProvider time,
    ILogger<LeaderElection> logger) : BackgroundService
{
    /// <summary>The lock's key: any number, the same for every instance of one deployment.</summary>
    internal const long LockKey = 0x4D696C6C50756C73; // "MillPuls"

    private NpgsqlDataSource? _dataSource;
    private NpgsqlConnection? _connection;
    private DateTimeOffset _uncertainSince;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            leadership.Set(LeaderState.Leader, time.GetUtcNow());
            return;
        }

        // Not pooled: a pooled connection would keep the lock after being "closed" back into the pool.
        var connectionString = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("millpulse"))
        {
            Pooling = false,
            KeepAlive = 5,
            Timeout = 5,
        }.ConnectionString;
        _dataSource = NpgsqlDataSource.Create(connectionString);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (leadership.State == LeaderState.Leader)
                {
                    await using var check = new NpgsqlCommand("SELECT 1", _connection);
                    await check.ExecuteScalarAsync(stoppingToken);
                }
                else
                {
                    await TryTakeLockAsync(stoppingToken);
                }
            }
            catch (Exception ex) when (ex is NpgsqlException or SocketException or TimeoutException or InvalidOperationException
                && !stoppingToken.IsCancellationRequested)
            {
                await CloseConnectionAsync();
                if (leadership.State == LeaderState.Leader)
                {
                    _uncertainSince = time.GetUtcNow();
                    leadership.Set(LeaderState.Uncertain, _uncertainSince);
                    LogUncertain(logger, ex.Message);
                }
            }

            if (leadership.State == LeaderState.Uncertain && time.GetUtcNow() - _uncertainSince > options.Value.UncertainFor)
            {
                leadership.Set(LeaderState.Follower, time.GetUtcNow());
                LogSteppedDown(logger, "the database has been out of reach for too long");
            }

            var wait = leadership.State == LeaderState.Uncertain ? options.Value.UncertainRetry : options.Value.CheckInterval;
            await Task.Delay(wait, time, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        if (_connection is not null)
        {
            // Hand over at once rather than when the connection times out.
            try
            {
                await using var unlock = new NpgsqlCommand("SELECT pg_advisory_unlock($1)", _connection);
                unlock.Parameters.Add(new NpgsqlParameter<long> { TypedValue = LockKey });
                await unlock.ExecuteScalarAsync(cancellationToken);
            }
            catch (NpgsqlException)
            {
                // The connection is going anyway, and with it the lock.
            }
        }

        await CloseConnectionAsync();
        leadership.Set(LeaderState.Follower, time.GetUtcNow());
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync();
        }
    }

    private async Task TryTakeLockAsync(CancellationToken cancellationToken)
    {
        var connection = await _dataSource!.OpenConnectionAsync(cancellationToken);
        await using (var take = new NpgsqlCommand("SELECT pg_try_advisory_lock($1)", connection))
        {
            take.Parameters.Add(new NpgsqlParameter<long> { TypedValue = LockKey });
            if (await take.ExecuteScalarAsync(cancellationToken) is not true)
            {
                await connection.DisposeAsync();
                if (leadership.State == LeaderState.Uncertain)
                {
                    // Another instance leads now. What this one queued meanwhile is still written (see above).
                    leadership.Set(LeaderState.Follower, time.GetUtcNow());
                    LogSteppedDown(logger, "another instance took over; writing what this one queued meanwhile");
                }

                return;
            }
        }

        _connection = connection;
        if (leadership.State == LeaderState.Uncertain)
        {
            leadership.Set(LeaderState.Leader, time.GetUtcNow());
            LogElected(logger, "again, writing what it queued meanwhile");
        }
        else
        {
            // Taking over: the previous leader may have died with readings it had not stored yet.
            var requeued = buffer.RequeueRecent();
            leadership.Set(LeaderState.Leader, time.GetUtcNow());
            LogElected(logger, $"and is re-writing the last {requeued:N0} readings in case the previous leader had not stored them");
        }
    }

    private async Task CloseConnectionAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
            _connection = null;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "This instance is the leader {Note}")]
    private static partial void LogElected(ILogger logger, string note);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Lost the connection that holds the leader lock ({Reason}); queueing readings until it is clear who leads")]
    private static partial void LogUncertain(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No longer the leader: {Reason}")]
    private static partial void LogSteppedDown(ILogger logger, string reason);
}
