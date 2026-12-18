namespace MillPulse.LoadTest;

/// <summary>Latencies in tenth-of-a-millisecond buckets up to 10 s, safe to record into from many threads.</summary>
public sealed class Histogram
{
    private const int BucketsPerMs = 10;
    private const int MaxMs = 10_000;
    private readonly long[] _buckets = new long[MaxMs * BucketsPerMs + 1];
    private long _count;
    private long _maxTicks;

    public long Count => Interlocked.Read(ref _count);

    public void Record(double milliseconds)
    {
        var bucket = (int)Math.Clamp(milliseconds * BucketsPerMs, 0, _buckets.Length - 1);
        Interlocked.Increment(ref _buckets[bucket]);
        Interlocked.Increment(ref _count);
        var ticks = (long)(milliseconds * 10_000);
        long seen;
        while (ticks > (seen = Interlocked.Read(ref _maxTicks)) && Interlocked.CompareExchange(ref _maxTicks, ticks, seen) != seen)
        {
        }
    }

    public double Max => Interlocked.Read(ref _maxTicks) / 10_000.0;

    public double Percentile(double p)
    {
        var total = Count;
        if (total == 0)
        {
            return 0;
        }

        var target = (long)Math.Ceiling(total * p / 100);
        long seen = 0;
        for (var i = 0; i < _buckets.Length; i++)
        {
            seen += Interlocked.Read(ref _buckets[i]);
            if (seen >= target)
            {
                return (double)i / BucketsPerMs;
            }
        }

        return MaxMs;
    }
}
