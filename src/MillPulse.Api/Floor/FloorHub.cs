using Microsoft.AspNetCore.SignalR;
using MillPulse.Core.Live;

namespace MillPulse.Api.Floor;

/// <summary>Methods the server calls on connected browsers.</summary>
public interface IFloorClient
{
    Task FloorDelta(FloorDeltaDto delta);
}

/// <summary>
/// Real-time floor feed. Clients receive <see cref="IFloorClient.FloorDelta"/> pushes and call
/// <see cref="GetSnapshot"/> once after connecting (and after every reconnect) to get the full picture.
/// </summary>
public sealed class FloorHub(LiveFloorState floor) : Hub<IFloorClient>
{
    public const string Path = "/hubs/floor";

    public FloorSnapshotDto GetSnapshot() => new(floor.Snapshot(), floor.Totals());
}
