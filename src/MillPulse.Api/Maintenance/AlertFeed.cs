using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using MillPulse.Api.Data;
using MillPulse.Api.Floor;

namespace MillPulse.Api.Maintenance;

/// <summary>
/// The open alerts, kept in memory for the live floor's snapshot and pushed to every browser whenever they change,
/// whether the alert service or a person changed them.
/// </summary>
public sealed class AlertFeed(IHubContext<FloorHub, IFloorClient> hub)
{
    private volatile IReadOnlyList<AlertDto> _open = [];

    public IReadOnlyList<AlertDto> Open => _open;

    public async Task RefreshAsync(MillDbContext db, CancellationToken cancellationToken)
    {
        _open = await db.Alerts
            .AsNoTracking()
            .Where(a => a.ResolvedAt == null)
            .OrderByDescending(a => a.RaisedAt)
            .ToDtos()
            .ToListAsync(cancellationToken);
        await hub.Clients.All.AlertsChanged(_open);
    }
}
