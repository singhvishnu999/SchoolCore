using SchoolFeeBackend.Application.Services;

namespace SchoolFeeBackend.Tests.Unit;

public class UserPermissionsTests
{
    private static readonly UserActor SuperAdmin = new("sa", "sa", "SuperAdmin", null);
    private static readonly UserActor Admin = new("a", "a", "Admin", "sch-a");
    private static readonly UserActor Staff = new("s", "s", "Staff", "sch-a");

    [Theory]
    [InlineData("SuperAdmin", null)]
    [InlineData("Admin", "sch-a")]
    [InlineData("Admin", "sch-b")]
    [InlineData("Staff", "sch-b")]
    public void SuperAdmin_can_manage_everyone(string role, string? schoolId) => Assert.True(UserPermissions.CanManage(SuperAdmin, role, schoolId));

    [Theory]
    [InlineData("Staff", "sch-a", true)]
    [InlineData("Staff", "sch-b", false)]
    [InlineData("Staff", null, false)]
    [InlineData("Admin", "sch-a", false)]
    [InlineData("Admin", "sch-b", false)]
    [InlineData("SuperAdmin", null, false)]
    [InlineData("staff", "sch-a", false)]
    public void Admin_can_manage_only_own_school_Staff(string role, string? schoolId, bool expected)
        => Assert.Equal(expected, UserPermissions.CanManage(Admin, role, schoolId));

    [Fact]
    public void Admin_without_a_school_manages_nobody()
        => Assert.False(UserPermissions.CanManage(Admin with { SchoolId = null }, "Staff", null));

    [Theory]
    [InlineData("Staff", "sch-a")]
    [InlineData("Admin", "sch-a")]
    public void Staff_and_unknown_roles_manage_nobody(string role, string? schoolId)
    {
        Assert.False(UserPermissions.CanManage(Staff, role, schoolId));
        Assert.False(UserPermissions.CanManage(Staff with { Role = null }, role, schoolId));
        Assert.False(UserPermissions.CanManageUsers(Staff));
    }

    [Theory]
    [InlineData("SuperAdmin", true)]
    [InlineData("Admin", true)]
    [InlineData("Staff", true)]
    [InlineData("Manager", false)]
    [InlineData("admin", false)]
    [InlineData(" Staff", false)]
    [InlineData(null, false)]
    public void Known_roles_are_exact_matches(string? role, bool expected) => Assert.Equal(expected, UserPermissions.IsKnownRole(role));
}
