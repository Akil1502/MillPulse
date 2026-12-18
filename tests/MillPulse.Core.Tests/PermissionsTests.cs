using MillPulse.Core.Users;

namespace MillPulse.Core.Tests;

public sealed class PermissionsTests
{
    [Theory]
    [InlineData(Role.Operator, "ConfirmStops,HandleAlerts")]
    [InlineData(Role.Maintenance, "HandleAlerts,DoMaintenance")]
    [InlineData(Role.Supervisor, "ConfirmStops,HandleAlerts,DoMaintenance,RunScenarios,ViewAudit")]
    [InlineData(Role.Manager, "ConfirmStops,HandleAlerts,DoMaintenance,RunScenarios,ViewAudit,ManageUsers,ViewDiagnostics")]
    public void Each_role_has_exactly_its_permissions(Role role, string expected)
    {
        Assert.Equal(expected, string.Join(",", Permissions.Of(role).Order()));
    }

    [Fact]
    public void Only_managers_manage_users_and_only_operators_and_up_confirm_stops()
    {
        Assert.Equal([Role.Manager], Permissions.RolesWith(Permission.ManageUsers));
        Assert.Equal([Role.Operator, Role.Supervisor, Role.Manager], Permissions.RolesWith(Permission.ConfirmStops));
        Assert.Equal([Role.Maintenance, Role.Supervisor, Role.Manager], Permissions.RolesWith(Permission.DoMaintenance));
    }

    [Fact]
    public void Every_permission_belongs_to_some_role_and_an_unknown_role_has_none()
    {
        Assert.All(Enum.GetValues<Permission>(), p => Assert.NotEmpty(Permissions.RolesWith(p)));
        Assert.Empty(Permissions.Of((Role)99));
    }
}
