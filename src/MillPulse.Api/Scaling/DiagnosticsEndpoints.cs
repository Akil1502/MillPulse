using MillPulse.Api.Floor;
using MillPulse.Api.Telemetry;
using MillPulse.Core.Live;

namespace MillPulse.Api.Scaling;

/// <param name="Leader">Whether this instance writes telemetry and runs the background jobs.</param>
/// <param name="ConnectedClients">Browsers connected to this instance's hub.</param>
public sealed record DiagnosticsDto(
    string Instance,
    bool Leader,
    DateTimeOffset? LeaderSince,
    DateTimeOffset StartedAt,
    int Machines,
    int ConnectedClients,
    IngestionTotals Telemetry,
    BroadcastTotals Broadcast,
    long WorkingSetBytes,
    long ManagedHeapBytes,
    double ProcessorTimeMs);

public static class DiagnosticsEndpoints
{
    public const string InstanceHeader = "X-MillPulse-Instance";

    public static IEndpointRouteBuilder MapDiagnosticsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/diagnostics", (InstanceInfo instance, Leadership leadership, LiveFloorState floor,
                ConnectionCounter connections, TelemetryPipeline pipeline, BroadcastStats broadcast) =>
            new DiagnosticsDto(
                instance.Name, leadership.IsLeader, leadership.Since, instance.StartedAt, floor.MachineCount,
                connections.Count, pipeline.Totals, broadcast.Totals, Environment.WorkingSet, GC.GetTotalMemory(false),
                System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime.TotalMilliseconds))
            .WithTags("Diagnostics")
            .RequireAuthorization(nameof(MillPulse.Core.Users.Permission.ViewDiagnostics))
            .WithSummary("This instance: whether it leads, its browsers, and what it has received, stored and dropped.");
        return app;
    }

    /// <summary>Names the instance that answered on every response, to see the load balancer at work.</summary>
    public static IApplicationBuilder UseInstanceHeader(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            context.Response.Headers[InstanceHeader] = context.RequestServices.GetRequiredService<InstanceInfo>().Name;
            return next(context);
        });
}
