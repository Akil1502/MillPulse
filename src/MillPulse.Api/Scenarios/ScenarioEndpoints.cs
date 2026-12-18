using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using MillPulse.Api.Data;
using MillPulse.Api.Telemetry;
using MillPulse.Core.Users;
using MillPulse.Api.Users;
using MillPulse.Core.Telemetry;

namespace MillPulse.Api.Scenarios;

/// <param name="SectionCode">The section to cut power to, for example "RA".</param>
/// <param name="DurationSeconds">How long the power stays off: 10 to 600 seconds.</param>
public sealed record PowerCutRequest(
    [Required, StringLength(8, MinimumLength = 2)] string SectionCode,
    [Range(10, 600)] int DurationSeconds = 60);

/// <param name="MachineCode">The machine whose motor develops a fault, for example "RA-07".</param>
public sealed record OverheatRequest([Required, StringLength(16, MinimumLength = 2)] string MachineCode);

/// <param name="SectionCode">The section whose humidification goes wrong, for example "RA".</param>
/// <param name="Change">Percentage points the humidity moves: -25 to 25, not 0.</param>
/// <param name="DurationSeconds">How long until it is set right again: 60 to 1800 seconds.</param>
public sealed record HumidityDriftRequest(
    [Required, StringLength(8, MinimumLength = 2)] string SectionCode,
    [Range(-25, 25)] double Change = 15,
    [Range(60, 1800)] int DurationSeconds = 600);

public sealed record ScenarioResult(string Message);

/// <summary>
/// Demo controls: make something happen on the floor so a visitor can watch the system react.
/// Rate-limited per client because the public demo has no sign-in yet.
/// </summary>
public static class ScenarioEndpoints
{
    public const string RateLimitPolicy = "scenarios";

    public static IEndpointRouteBuilder MapScenarioEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/scenarios")
            .WithTags("Demo scenarios")
            .RequireRateLimiting(RateLimitPolicy)
            .RequireAuthorization(nameof(Permission.RunScenarios))
            .AddEndpointFilter(RecordRunAsync);

        group.MapPost("/power-cut", PowerCutAsync)
            .WithName("SimulatePowerCut")
            .WithSummary("Cuts power to one section; machines restart one by one when it returns.");

        group.MapPost("/restore", RestoreAsync)
            .WithName("RestorePower")
            .WithSummary("Ends every power cut early and puts humidity back to normal.");

        group.MapPost("/overheat", OverheatAsync)
            .WithName("SimulateOverheating")
            .WithSummary("Gives one machine a motor fault: it heats up for a few minutes, then trips until repaired.");

        group.MapPost("/humidity", HumidityDriftAsync)
            .WithName("SimulateHumidityDrift")
            .WithSummary("Moves one section's humidity away from its set point for a while; end breaks follow.");

        return app;
    }

    private static async Task<Results<Accepted<ScenarioResult>, ProblemHttpResult>> PowerCutAsync(
        PowerCutRequest request, MillDbContext db, ISimulatorCommandSender sender, CancellationToken cancellationToken)
    {
        var sectionName = await db.Sections
            .AsNoTracking()
            .Where(s => s.Code == request.SectionCode)
            .Select(s => s.Name)
            .FirstOrDefaultAsync(cancellationToken);
        if (sectionName is null)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Unknown section",
                detail: $"There is no section with code '{request.SectionCode}'.");
        }

        var command = new SimulatorCommand(SimulatorCommandType.PowerCut, request.SectionCode, request.DurationSeconds);
        if (!await sender.SendAsync(command, cancellationToken))
        {
            return SimulatorUnavailable();
        }

        return TypedResults.Accepted(
            (string?)null, new ScenarioResult($"Power cut in {sectionName} for {request.DurationSeconds} seconds."));
    }

    private static async Task<Results<Accepted<ScenarioResult>, ProblemHttpResult>> RestoreAsync(
        ISimulatorCommandSender sender, CancellationToken cancellationToken)
    {
        if (!await sender.SendAsync(new SimulatorCommand(SimulatorCommandType.RestoreAll), cancellationToken))
        {
            return SimulatorUnavailable();
        }

        return TypedResults.Accepted(
            (string?)null, new ScenarioResult("Power and humidity back to normal. Machines are restarting."));
    }

    private static async Task<Results<Accepted<ScenarioResult>, ProblemHttpResult>> OverheatAsync(
        OverheatRequest request, MillDbContext db, ISimulatorCommandSender sender, CancellationToken cancellationToken)
    {
        var machine = await db.Machines
            .AsNoTracking()
            .Where(m => m.Code == request.MachineCode)
            .Select(m => new { m.Id, m.Code })
            .FirstOrDefaultAsync(cancellationToken);
        if (machine is null)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Unknown machine",
                detail: $"There is no machine with code '{request.MachineCode}'.");
        }

        if (!await sender.SendAsync(new SimulatorCommand(SimulatorCommandType.Overheat, MachineId: machine.Id), cancellationToken))
        {
            return SimulatorUnavailable();
        }

        return TypedResults.Accepted((string?)null, new ScenarioResult(
            $"{machine.Code} has a motor fault. Its temperature will climb for a few minutes before it trips."));
    }

    private static async Task<Results<Accepted<ScenarioResult>, ProblemHttpResult>> HumidityDriftAsync(
        HumidityDriftRequest request, MillDbContext db, ISimulatorCommandSender sender, CancellationToken cancellationToken)
    {
        if (Math.Abs(request.Change) < 1)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "No change",
                detail: "Move the humidity by at least one percentage point.");
        }

        var sectionName = await db.Sections
            .AsNoTracking()
            .Where(s => s.Code == request.SectionCode)
            .Select(s => s.Name)
            .FirstOrDefaultAsync(cancellationToken);
        if (sectionName is null)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Unknown section",
                detail: $"There is no section with code '{request.SectionCode}'.");
        }

        var command = new SimulatorCommand(
            SimulatorCommandType.HumidityDrift, request.SectionCode, request.DurationSeconds, Amount: request.Change);
        if (!await sender.SendAsync(command, cancellationToken))
        {
            return SimulatorUnavailable();
        }

        var direction = request.Change > 0 ? "up" : "down";
        return TypedResults.Accepted((string?)null, new ScenarioResult(
            $"Humidity in {sectionName} is drifting {direction} by {Math.Abs(request.Change):0} points for {request.DurationSeconds / 60} minutes."));
    }

    /// <summary>Records every scenario that was sent to the simulator in the audit trail, with what it did.</summary>
    private static async ValueTask<object?> RecordRunAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var result = await next(context);
        if (result is INestedHttpResult { Result: Accepted<ScenarioResult> { Value: { } run } })
        {
            var http = context.HttpContext;
            var db = http.RequestServices.GetRequiredService<MillDbContext>();
            var now = http.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
            db.Record(http.User, AuditAction.ScenarioRun, now, http.Request.Path.Value?.Split('/')[^1], run.Message);
            await db.SaveChangesAsync(http.RequestAborted);
        }

        return result;
    }

    private static ProblemHttpResult SimulatorUnavailable() => TypedResults.Problem(
        statusCode: StatusCodes.Status503ServiceUnavailable,
        title: "Simulator unreachable",
        detail: "The API is not connected to the MQTT broker, so the command could not be sent. Try again shortly.");
}
