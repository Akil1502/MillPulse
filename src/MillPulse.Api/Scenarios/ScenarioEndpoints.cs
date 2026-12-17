using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using MillPulse.Api.Data;
using MillPulse.Api.Telemetry;
using MillPulse.Core.Telemetry;

namespace MillPulse.Api.Scenarios;

/// <param name="SectionCode">The section to cut power to, for example "RA".</param>
/// <param name="DurationSeconds">How long the power stays off: 10 to 600 seconds.</param>
public sealed record PowerCutRequest(
    [Required, StringLength(8, MinimumLength = 2)] string SectionCode,
    [Range(10, 600)] int DurationSeconds = 60);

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
            .RequireRateLimiting(RateLimitPolicy);

        group.MapPost("/power-cut", PowerCutAsync)
            .WithName("SimulatePowerCut")
            .WithSummary("Cuts power to one section; machines restart one by one when it returns.");

        group.MapPost("/restore", RestoreAsync)
            .WithName("RestorePower")
            .WithSummary("Ends every power cut early.");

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

        return TypedResults.Accepted((string?)null, new ScenarioResult("Power restored. Machines are restarting."));
    }

    private static ProblemHttpResult SimulatorUnavailable() => TypedResults.Problem(
        statusCode: StatusCodes.Status503ServiceUnavailable,
        title: "Simulator unreachable",
        detail: "The API is not connected to the MQTT broker, so the command could not be sent. Try again shortly.");
}
