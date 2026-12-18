using MillPulse.Api.Data;
using MillPulse.Core.Alerts;

namespace MillPulse.Api.Maintenance;

public sealed record AlertDto(
    long Id,
    AlertRule Rule,
    AlertSeverity Severity,
    string SectionCode,
    string SectionName,
    int? MachineId,
    string? MachineCode,
    string Message,
    double Value,
    double Limit,
    DateTimeOffset RaisedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? AcknowledgedAt,
    string? AcknowledgedBy,
    DateTimeOffset? EscalatedAt,
    string? EscalatedBy,
    bool AutoEscalated,
    DateTimeOffset? ResolvedAt,
    long? WorkOrderId,
    WorkOrderStatus? WorkOrderStatus);

public sealed record WorkOrderDto(
    long Id,
    string Title,
    string? Description,
    string? Notes,
    WorkOrderPriority Priority,
    WorkOrderStatus Status,
    string SectionCode,
    int? MachineId,
    string? MachineCode,
    long? AlertId,
    AlertRule? AlertRule,
    DateTimeOffset CreatedAt,
    string? CreatedBy,
    DateTimeOffset? StartedAt,
    string? StartedBy,
    DateTimeOffset? CompletedAt,
    string? CompletedBy);

/// <param name="MtbfHours">Mean time between failures, in running hours; empty with no failures.</param>
/// <param name="MttrMinutes">Mean time to repair, from the failures that have ended; empty with none.</param>
public sealed record MachineReliabilityDto(
    int Id,
    string Code,
    string SectionCode,
    int Failures,
    double RunHours,
    double RepairHours,
    double? MtbfHours,
    double? MttrMinutes,
    int OpenWorkOrders);

/// <param name="MeanMinutesToAcknowledge">How long alerts raised in the period waited to be acknowledged, on average.</param>
public sealed record ReliabilityReportDto(
    int Days,
    DateTimeOffset From,
    int Failures,
    double RunHours,
    double? MtbfHours,
    double? MttrMinutes,
    int AlertsRaised,
    double? MeanMinutesToAcknowledge,
    int OpenWorkOrders,
    IReadOnlyList<MachineReliabilityDto> Machines);

public static class MaintenanceQueries
{
    public static IQueryable<AlertDto> ToDtos(this IQueryable<Alert> alerts) => alerts.Select(a => new AlertDto(
        a.Id, a.Rule, a.Severity, a.Section.Code, a.Section.Name, a.MachineId, a.Machine == null ? null : a.Machine.Code,
        a.Message, a.Value, a.Limit, a.RaisedAt, a.UpdatedAt,
        a.AcknowledgedAt, a.AcknowledgedBy == null ? null : a.AcknowledgedBy.DisplayName,
        a.EscalatedAt, a.EscalatedBy == null ? null : a.EscalatedBy.DisplayName,
        a.AutoEscalated,
        a.ResolvedAt,
        a.WorkOrder == null ? null : a.WorkOrder.Id,
        a.WorkOrder == null ? null : a.WorkOrder.Status));

    public static IQueryable<WorkOrderDto> ToDtos(this IQueryable<WorkOrder> orders) => orders.Select(w => new WorkOrderDto(
        w.Id, w.Title, w.Description, w.Notes, w.Priority, w.Status, w.Section.Code, w.MachineId,
        w.Machine == null ? null : w.Machine.Code,
        w.AlertId,
        w.Alert == null ? null : w.Alert.Rule,
        w.CreatedAt, w.CreatedBy == null ? null : w.CreatedBy.DisplayName,
        w.StartedAt, w.StartedBy == null ? null : w.StartedBy.DisplayName,
        w.CompletedAt, w.CompletedBy == null ? null : w.CompletedBy.DisplayName));
}
