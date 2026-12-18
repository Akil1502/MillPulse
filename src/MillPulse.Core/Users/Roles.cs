using System.Collections.Frozen;

namespace MillPulse.Core.Users;

/// <summary>Who someone is on the mill floor. Each user has one role.</summary>
public enum Role
{
    /// <summary>Runs machines on the floor: confirms why machines stopped and handles alerts.</summary>
    Operator = 1,

    /// <summary>A fitter or electrician: handles alerts and carries out work orders.</summary>
    Maintenance = 2,

    /// <summary>Runs a shift: everything on the floor, plus the demo scenarios and the audit log.</summary>
    Supervisor = 3,

    /// <summary>Everything, plus managing users.</summary>
    Manager = 4,
}

/// <summary>What a role may do. Seeing the floor, reports, replays and maintenance needs only signing in.</summary>
public enum Permission
{
    ConfirmStops = 1,
    HandleAlerts = 2,
    DoMaintenance = 3,
    RunScenarios = 4,
    ViewAudit = 5,
    ManageUsers = 6,
    ViewDiagnostics = 7,
}

/// <summary>
/// The one place that says which role may do what. The API builds its authorization policies from it, and sends a
/// user's permissions to the browser, which shows only the actions the user may take.
/// </summary>
public static class Permissions
{
    private static readonly FrozenDictionary<Role, FrozenSet<Permission>> ByRole = new Dictionary<Role, FrozenSet<Permission>>
    {
        [Role.Operator] = Set(Permission.ConfirmStops, Permission.HandleAlerts),
        [Role.Maintenance] = Set(Permission.HandleAlerts, Permission.DoMaintenance),
        [Role.Supervisor] = Set(
            Permission.ConfirmStops, Permission.HandleAlerts, Permission.DoMaintenance, Permission.RunScenarios,
            Permission.ViewAudit),
        [Role.Manager] = Enum.GetValues<Permission>().ToFrozenSet(),
    }.ToFrozenDictionary();

    public static IReadOnlySet<Permission> Of(Role role) => ByRole.TryGetValue(role, out var set) ? set : FrozenSet<Permission>.Empty;

    public static bool Allows(Role role, Permission permission) => Of(role).Contains(permission);

    /// <summary>The roles that have a permission, for building an authorization policy.</summary>
    public static IReadOnlyList<Role> RolesWith(Permission permission) =>
        Enum.GetValues<Role>().Where(role => Allows(role, permission)).ToList();

    private static FrozenSet<Permission> Set(params Permission[] permissions) => permissions.ToFrozenSet();
}
