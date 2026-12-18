namespace MillPulse.Api.Scaling;

/// <summary>Which API instance this is, for the diagnostics endpoint, a response header and the live floor.</summary>
public sealed class InstanceInfo(IConfiguration configuration, TimeProvider time)
{
    public string Name { get; } = configuration["Instance:Name"]
        ?? $"{Environment.MachineName.ToLowerInvariant()}-{Environment.ProcessId}";

    public DateTimeOffset StartedAt { get; } = time.GetUtcNow();
}

/// <summary>Counts the browsers connected to this instance's hub.</summary>
public sealed class ConnectionCounter
{
    private int _count;

    public int Count => Volatile.Read(ref _count);

    public void Connected() => Interlocked.Increment(ref _count);

    public void Disconnected() => Interlocked.Decrement(ref _count);
}
