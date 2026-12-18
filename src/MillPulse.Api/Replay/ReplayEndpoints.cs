using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using MillPulse.Core.Shifts;

namespace MillPulse.Api.Replay;

public static class ReplayEndpoints
{
    public static IEndpointRouteBuilder MapReplayEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/replay", GetAsync)
            .WithTags("Replay")
            .WithSummary("A shift to replay, by date and shift name or by any instant in it (at).");
        return app;
    }

    private static async Task<Results<Ok<ReplayDto>, NotFound<ProblemDetails>, ValidationProblem>> GetAsync(
        ReplayService replay, CancellationToken cancellationToken,
        DateOnly? date = null, string? shift = null, DateTimeOffset? at = null)
    {
        if (at is { } instant)
        {
            (date, shift) = replay.ShiftAt(instant);
        }

        if (date is null || !ShiftCalendar.IsShiftName(shift))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["shift"] = ["Give a date and a shift (A, B or C), or an instant with at."],
            });
        }

        return await replay.GetAsync(date.Value, shift!, cancellationToken) is { } result
            ? TypedResults.Ok(result)
            : TypedResults.NotFound(new ProblemDetails
            {
                Title = "Shift not started",
                Detail = "This shift has not started yet, so there is nothing to replay.",
                Status = StatusCodes.Status404NotFound,
            });
    }
}
