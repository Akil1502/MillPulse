using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using MillPulse.Api.Data;
using MillPulse.Api.Floor;
using MillPulse.Api.Scaling;

namespace MillPulse.Api.Maintenance;

/// <summary>
/// The open alerts, kept in memory for the live floor's snapshot and pushed to this instance's browsers whenever
/// they change. Other instances hear about a change through <see cref="IChangeNotifier"/> and refresh their own.
/// </summary>
public sealed class AlertFeed(IHubContext<FloorHub, IFloorClient> hub, IChangeNotifier notifier, TimeProvider time)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile IReadOnlyList<AlertDto> _open = [];

    public IReadOnlyList<AlertDto> Open => _open;

    /// <summary>After a change made on this instance: reload, push to this instance's browsers and tell the others.</summary>
    public async Task RefreshAsync(MillDbContext db, CancellationToken cancellationToken)
    {
        await ReloadAsync(db, onlyIfChanged: false, cancellationToken);
        await notifier.PublishAsync(ChangeTopics.Alerts, cancellationToken);
    }

    /// <summary>After a change made elsewhere: reload, and push only if something differs.</summary>
    public Task RefreshLocalAsync(MillDbContext db, CancellationToken cancellationToken) =>
        ReloadAsync(db, onlyIfChanged: true, cancellationToken);

    private async Task ReloadAsync(MillDbContext db, bool onlyIfChanged, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var open = await db.Alerts
                .AsNoTracking()
                .Where(a => a.ResolvedAt == null)
                .OrderByDescending(a => a.RaisedAt)
                .ToDtos()
                .ToListAsync(cancellationToken);
            if (onlyIfChanged && open.SequenceEqual(_open))
            {
                return;
            }

            _open = open;
            // Do not keep the request (or job) that changed an alert waiting on a browser that does not read.
            await hub.Clients.All.AlertsChanged(open).WithPatience(TimeSpan.FromSeconds(1), time);
        }
        finally
        {
            _gate.Release();
        }
    }
}
