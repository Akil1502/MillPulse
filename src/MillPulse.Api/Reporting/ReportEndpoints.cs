using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using MillPulse.Core.Shifts;

namespace MillPulse.Api.Reporting;

public static class ReportEndpoints
{
    public static IEndpointRouteBuilder MapReportEndpoints(this IEndpointRouteBuilder app)
    {
        var reports = app.MapGroup("/api/reports").WithTags("Reports");

        reports.MapGet("/shifts", RecentShifts)
            .WithSummary("The most recent shifts with their plant OEE, newest first.");
        reports.MapGet("/shift", ShiftReport)
            .WithSummary("OEE, losses, sections, hours and machines for one shift.");
        reports.MapGet("/shift.xlsx", ShiftWorkbook)
            .WithSummary("The same shift report as an Excel workbook.");

        return app;
    }

    private static async Task<Ok<IReadOnlyList<ShiftSummaryDto>>> RecentShifts(
        ShiftReportService reports, CancellationToken cancellationToken, int count = 21) =>
        TypedResults.Ok(await reports.RecentAsync(Math.Clamp(count, 1, 93), cancellationToken));

    private static async Task<Results<Ok<ShiftReportDto>, NotFound<ProblemDetails>, ValidationProblem>> ShiftReport(
        DateOnly date, string shift, ShiftReportService reports, CancellationToken cancellationToken)
    {
        if (!ShiftCalendar.IsShiftName(shift))
        {
            return InvalidShift();
        }

        return await reports.GetAsync(date, shift, cancellationToken) is { } report
            ? TypedResults.Ok(report)
            : NotStarted();
    }

    private static async Task<Results<FileContentHttpResult, NotFound<ProblemDetails>, ValidationProblem>> ShiftWorkbook(
        DateOnly date, string shift, ShiftReportService reports, ShiftCalendar calendar, CancellationToken cancellationToken)
    {
        if (!ShiftCalendar.IsShiftName(shift))
        {
            return InvalidShift();
        }

        if (await reports.GetAsync(date, shift, cancellationToken) is not { } report)
        {
            return NotStarted();
        }

        return TypedResults.File(
            ShiftReportWorkbook.Create(report, calendar.TimeZone),
            ShiftReportWorkbook.ContentType,
            ShiftReportWorkbook.FileName(report));
    }

    private static ValidationProblem InvalidShift() => TypedResults.ValidationProblem(
        new Dictionary<string, string[]> { ["shift"] = ["Shift must be A, B or C."] });

    private static NotFound<ProblemDetails> NotStarted() => TypedResults.NotFound(new ProblemDetails
    {
        Title = "Shift not started",
        Detail = "This shift has not started yet, so there is no report for it.",
        Status = StatusCodes.Status404NotFound,
    });
}
