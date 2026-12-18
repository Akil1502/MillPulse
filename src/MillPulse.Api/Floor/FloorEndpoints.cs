using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MillPulse.Api.Data;
using MillPulse.Api.Maintenance;
using MillPulse.Api.Plant;
using MillPulse.Core.Floor;
using MillPulse.Core.Live;

namespace MillPulse.Api.Floor;

public static class FloorEndpoints
{
    public static IEndpointRouteBuilder MapFloorEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api").WithTags("Floor");

        group.MapGet("/floor", GetLayoutAsync)
            .WithName("GetFloorLayout")
            .WithSummary("The floor layout: sections in process order and their machines, with ratings.");

        group.MapGet("/floor/live", (LiveFloorState floor, AlertFeed alerts, Scaling.InstanceInfo instance) =>
                new FloorSnapshotDto(floor.Snapshot(), floor.Totals(), alerts.Open, instance.Name))
            .WithName("GetLiveFloor")
            .WithSummary("Every machine's current state and the plant totals. Browsers use the SignalR hub instead.");

        group.MapGet("/machines", GetMachinesAsync)
            .RequireAuthorization(Users.GatewayKeyHandler.SchemeName)
            .WithName("GetMachines")
            .WithSummary("Flat list of machines, as used by the telemetry gateway (the simulator).");

        return app;
    }

    private static async Task<FloorLayoutDto> GetLayoutAsync(
        MillDbContext db, IOptions<PlantOptions> plant, CancellationToken cancellationToken)
    {
        var sections = await db.Sections
            .AsNoTracking()
            .OrderBy(s => s.DisplayOrder)
            .Select(s => new
            {
                s.Id,
                s.Code,
                s.Name,
                s.Kind,
                s.Columns,
                Machines = s.Machines
                    .OrderBy(m => m.Position)
                    .Select(m => new MachineDto(m.Id, m.Code, m.Position, m.RatedSpeed, m.RatedOutputKgPerHour))
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        return new FloorLayoutDto(
            plant.Value.Name,
            plant.Value.TimeZone,
            sections.Select(s =>
            {
                var profile = MachineProfile.For(s.Kind);
                return new SectionDto(
                    s.Id, s.Code, s.Name, s.Kind, profile.Label, s.Columns,
                    profile.SpeedLabel, profile.SpeedUnit, profile.BreaksLabel, s.Machines);
            }).ToList());
    }

    private static async Task<List<CatalogMachineDto>> GetMachinesAsync(MillDbContext db, CancellationToken cancellationToken) =>
        await db.Machines
            .AsNoTracking()
            .OrderBy(m => m.Id)
            .Select(m => new CatalogMachineDto(m.Id, m.Code, m.Section.Code, m.Kind))
            .ToListAsync(cancellationToken);
}
