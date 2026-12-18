using MillPulse.Core.Alerts;

namespace MillPulse.Api.Data;

/// <summary>
/// An alert raised by the rules. It stays open while its condition holds and is resolved, never deleted, when the
/// condition clears. People acknowledge it (seen, someone is on it) or escalate it (needs a supervisor).
/// </summary>
public sealed class Alert
{
    public long Id { get; set; }
    public AlertRule Rule { get; set; }

    /// <summary>The highest severity the alert reached while open.</summary>
    public AlertSeverity Severity { get; set; }

    /// <summary>"machine:12" or "section:RA": there is at most one open alert per rule and subject.</summary>
    public required string SubjectKey { get; set; }

    public int SectionId { get; set; }
    public Section Section { get; set; } = null!;
    public int? MachineId { get; set; }
    public Machine? Machine { get; set; }

    /// <summary>The rule's latest reading, for example "Motor at 58.4 °C, 13.4 °C above normal".</summary>
    public required string Message { get; set; }
    public double Value { get; set; }
    public double Limit { get; set; }

    public DateTimeOffset RaisedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    public int? AcknowledgedById { get; set; }
    public User? AcknowledgedBy { get; set; }
    public DateTimeOffset? EscalatedAt { get; set; }
    public int? EscalatedById { get; set; }
    public User? EscalatedBy { get; set; }

    /// <summary>Escalated because nobody acknowledged it in time, rather than by a person.</summary>
    public bool AutoEscalated { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }
    public WorkOrder? WorkOrder { get; set; }
}

public enum WorkOrderStatus
{
    Open = 1,
    InProgress = 2,
    Done = 3,
}

public enum WorkOrderPriority
{
    Normal = 1,
    Urgent = 2,
}

/// <summary>A job for the maintenance team on one machine or a section's equipment, often raised from an alert.</summary>
public sealed class WorkOrder
{
    public long Id { get; set; }
    public int SectionId { get; set; }
    public Section Section { get; set; } = null!;
    public int? MachineId { get; set; }
    public Machine? Machine { get; set; }
    public long? AlertId { get; set; }
    public Alert? Alert { get; set; }

    public required string Title { get; set; }

    /// <summary>What is wrong, as reported.</summary>
    public string? Description { get; set; }

    /// <summary>What was done, written when the job is completed.</summary>
    public string? Notes { get; set; }

    public WorkOrderPriority Priority { get; set; }
    public WorkOrderStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public int? CreatedById { get; set; }
    public User? CreatedBy { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public int? StartedById { get; set; }
    public User? StartedBy { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public int? CompletedById { get; set; }
    public User? CompletedBy { get; set; }
}
