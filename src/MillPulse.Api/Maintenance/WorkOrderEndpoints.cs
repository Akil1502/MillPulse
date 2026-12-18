using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MillPulse.Api.Data;
using MillPulse.Api.Downtime;
using MillPulse.Api.Telemetry;
using MillPulse.Core.Telemetry;

namespace MillPulse.Api.Maintenance;

/// <param name="MachineId">The machine to work on; or leave it out and give a section, for room equipment.</param>
public sealed record CreateWorkOrderRequest(
    [Required, StringLength(120, MinimumLength = 3)] string Title,
    [StringLength(500)] string? Description = null,
    int? MachineId = null,
    [StringLength(8)] string? SectionCode = null,
    WorkOrderPriority Priority = WorkOrderPriority.Normal);

public sealed record CompleteWorkOrderRequest([StringLength(500)] string? Notes = null);

public static partial class WorkOrderEndpoints
{
    public static IEndpointRouteBuilder MapWorkOrderEndpoints(this IEndpointRouteBuilder app)
    {
        var orders = app.MapGroup("/api/work-orders").WithTags("Work orders");

        orders.MapGet("/", ListAsync)
            .WithSummary("Work orders still to do, and those completed in the last days.");
        orders.MapPost("/", CreateAsync)
            .WithSummary("Raises a work order for a machine, or for a section's equipment.")
            .RequireRateLimiting(DowntimeEndpoints.RateLimitPolicy);
        orders.MapPost("/{id:long}/start", StartAsync)
            .WithSummary("A fitter has started on the job.")
            .RequireRateLimiting(DowntimeEndpoints.RateLimitPolicy);
        orders.MapPost("/{id:long}/complete", CompleteAsync)
            .WithSummary("The job is done. On the simulated floor this repairs the machine.")
            .RequireRateLimiting(DowntimeEndpoints.RateLimitPolicy);

        return app;
    }

    private static async Task<Ok<List<WorkOrderDto>>> ListAsync(
        MillDbContext db, TimeProvider time, CancellationToken cancellationToken, int days = 7)
    {
        var since = (time.GetUtcNow() - TimeSpan.FromDays(Math.Clamp(days, 1, 90))).ToUniversalTime();
        var orders = await db.WorkOrders.AsNoTracking()
            .Where(w => w.Status != WorkOrderStatus.Done || w.CompletedAt >= since)
            .OrderByDescending(w => w.CreatedAt)
            .Take(300)
            .ToDtos()
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(orders);
    }

    private static async Task<Results<Created<WorkOrderDto>, NotFound<ProblemDetails>, ValidationProblem>> CreateAsync(
        CreateWorkOrderRequest request, MillDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        int sectionId;
        if (request.MachineId is { } machineId)
        {
            var machine = await db.Machines.AsNoTracking().SingleOrDefaultAsync(m => m.Id == machineId, cancellationToken);
            if (machine is null)
            {
                return TypedResults.NotFound(new ProblemDetails
                {
                    Title = "Unknown machine",
                    Detail = $"There is no machine with id {machineId}.",
                    Status = StatusCodes.Status404NotFound,
                });
            }

            sectionId = machine.SectionId;
        }
        else if (request.SectionCode is { } code)
        {
            var section = await db.Sections.AsNoTracking().SingleOrDefaultAsync(s => s.Code == code, cancellationToken);
            if (section is null)
            {
                return TypedResults.NotFound(new ProblemDetails
                {
                    Title = "Unknown section",
                    Detail = $"There is no section with the code '{code}'.",
                    Status = StatusCodes.Status404NotFound,
                });
            }

            sectionId = section.Id;
        }
        else
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["machineId"] = ["Give the machine, or the section for room equipment."],
            });
        }

        var order = new WorkOrder
        {
            SectionId = sectionId,
            MachineId = request.MachineId,
            Title = request.Title.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            Priority = request.Priority,
            Status = WorkOrderStatus.Open,
            CreatedAt = time.GetUtcNow().ToUniversalTime(),
        };
        db.WorkOrders.Add(order);
        await db.SaveChangesAsync(cancellationToken);

        var dto = await db.WorkOrders.AsNoTracking().Where(w => w.Id == order.Id).ToDtos().SingleAsync(cancellationToken);
        return TypedResults.Created($"/api/work-orders/{order.Id}", dto);
    }

    private static async Task<Results<Ok<WorkOrderDto>, NotFound<ProblemDetails>, Conflict<ProblemDetails>>> StartAsync(
        long id, MillDbContext db, AlertFeed feed, TimeProvider time, CancellationToken cancellationToken)
    {
        var order = await db.WorkOrders.SingleOrDefaultAsync(w => w.Id == id, cancellationToken);
        if (order is null)
        {
            return TypedResults.NotFound(UnknownWorkOrder());
        }

        if (order.Status != WorkOrderStatus.Open)
        {
            return TypedResults.Conflict(WrongStatus(order, "started"));
        }

        order.Status = WorkOrderStatus.InProgress;
        order.StartedAt = time.GetUtcNow().ToUniversalTime();
        await db.SaveChangesAsync(cancellationToken);
        await RefreshFeedIfLinkedAsync(order, db, feed, cancellationToken);
        return TypedResults.Ok(await db.WorkOrders.AsNoTracking().Where(w => w.Id == id).ToDtos().SingleAsync(cancellationToken));
    }

    private static async Task<Results<Ok<WorkOrderDto>, NotFound<ProblemDetails>, Conflict<ProblemDetails>>> CompleteAsync(
        long id, CompleteWorkOrderRequest request, MillDbContext db, AlertFeed feed, ISimulatorCommandSender simulator,
        TimeProvider time, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var order = await db.WorkOrders.SingleOrDefaultAsync(w => w.Id == id, cancellationToken);
        if (order is null)
        {
            return TypedResults.NotFound(UnknownWorkOrder());
        }

        if (order.Status == WorkOrderStatus.Done)
        {
            return TypedResults.Conflict(WrongStatus(order, "completed"));
        }

        var now = time.GetUtcNow().ToUniversalTime();
        order.Status = WorkOrderStatus.Done;
        order.StartedAt ??= now;
        order.CompletedAt = now;
        order.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        await db.SaveChangesAsync(cancellationToken);
        await RefreshFeedIfLinkedAsync(order, db, feed, cancellationToken);

        // On the simulated floor, finishing the job is what fixes the machine.
        if (order.MachineId is { } machineId
            && !await simulator.SendAsync(new SimulatorCommand(SimulatorCommandType.Repair, MachineId: machineId), cancellationToken))
        {
            LogRepairNotSent(loggers.CreateLogger(typeof(WorkOrderEndpoints).FullName!), order.Id, machineId);
        }

        return TypedResults.Ok(await db.WorkOrders.AsNoTracking().Where(w => w.Id == id).ToDtos().SingleAsync(cancellationToken));
    }

    /// <summary>The alert feed shows each alert's work order status, so it changes with the work order.</summary>
    private static async Task RefreshFeedIfLinkedAsync(WorkOrder order, MillDbContext db, AlertFeed feed, CancellationToken cancellationToken)
    {
        if (order.AlertId is not null)
        {
            await feed.RefreshAsync(db, cancellationToken);
        }
    }

    private static ProblemDetails UnknownWorkOrder() => new()
    {
        Title = "Unknown work order",
        Detail = "There is no work order with this id.",
        Status = StatusCodes.Status404NotFound,
    };

    private static ProblemDetails WrongStatus(WorkOrder order, string action) => new()
    {
        Title = $"Work order cannot be {action}",
        Detail = order.Status switch
        {
            WorkOrderStatus.InProgress => $"Work order {order.Id} has already been started.",
            WorkOrderStatus.Done => $"Work order {order.Id} is already done.",
            _ => $"Work order {order.Id} is still open.",
        },
        Status = StatusCodes.Status409Conflict,
    };

    [LoggerMessage(Level = LogLevel.Warning, Message = "Work order {WorkOrderId} is done, but the repair could not be sent to the simulator for machine {MachineId}")]
    private static partial void LogRepairNotSent(ILogger logger, long workOrderId, int machineId);
}
