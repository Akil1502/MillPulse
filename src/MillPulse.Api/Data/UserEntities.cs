using Microsoft.AspNetCore.Identity;
using MillPulse.Core.Users;

namespace MillPulse.Api.Data;

/// <summary>Someone who signs in. Users are created by a manager; there is no sign-up.</summary>
public sealed class User : IdentityUser<int>
{
    public required string DisplayName { get; set; }
    public Role Role { get; set; }

    /// <summary>A deactivated user cannot sign in, and their session ends within a minute.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>One of the demo accounts the public demo signs in with. They cannot be changed or deactivated.</summary>
    public bool IsDemo { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastSignInAt { get; set; }
}

public enum AuditAction
{
    SignedIn = 1,
    SignInFailed = 2,
    SignedOut = 3,
    ScenarioRun = 10,
    StopReasonConfirmed = 20,
    AlertAcknowledged = 30,
    AlertEscalated = 31,
    AlertAutoEscalated = 32,
    WorkOrderCreated = 40,
    WorkOrderStarted = 41,
    WorkOrderCompleted = 42,
    UserCreated = 50,
    UserRoleChanged = 51,
    UserDeactivated = 52,
    UserReactivated = 53,
}

/// <summary>
/// Who did what, and when. Written in the same transaction as the change it records, so the log and the data never
/// disagree. Entries are only ever added.
/// </summary>
public sealed class AuditEntry
{
    public long Id { get; set; }
    public DateTimeOffset At { get; set; }

    /// <summary>Empty when the system acted by itself, for example escalating an alert nobody acknowledged.</summary>
    public int? UserId { get; set; }
    public User? User { get; set; }

    public AuditAction Action { get; set; }

    /// <summary>What it was done to, for example "RA-07" or "work order 12".</summary>
    public string? Target { get; set; }

    public string? Details { get; set; }
}
