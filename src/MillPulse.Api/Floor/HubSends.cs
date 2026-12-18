namespace MillPulse.Api.Floor;

public static class HubSends
{
    /// <summary>
    /// Waits for a broadcast to reach every browser, but no longer than <paramref name="patience"/>. SignalR writes
    /// to every connection at once, so healthy browsers have their copy straight away; only a browser that does not
    /// read (a frozen tab, a dead-slow link) keeps the send from completing, and it must not hold up the next
    /// broadcast to everyone else. Its write finishes or fails by itself: SignalR closes a connection whose send
    /// takes longer than its transport send timeout (10 seconds). See docs/load-testing.md.
    /// </summary>
    public static async Task WithPatience(this Task send, TimeSpan patience, TimeProvider time)
    {
        if (!send.IsCompleted && await Task.WhenAny(send, Task.Delay(patience, time)) != send)
        {
            // Observe the eventual failure (the slow connection closing), so it is not reported as unobserved.
            _ = send.ContinueWith(
                static t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return;
        }

        await send;
    }
}
