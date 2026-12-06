using System.Security.Claims;
using SchoolFeeBackend.Application.Services;

namespace SchoolFeeBackend.Tests.Unit;

public class TenantScopeTests
{
    private sealed record Row(string Id, string? SchoolId);

    private static readonly Row[] Rows =
    {
        new("a1", "sch-a"),
        new("a2", "sch-a"),
        new("b1", "sch-b"),
        new("none", null),
        new("empty", ""),
    };

    private static ClaimsPrincipal Principal(string? role, string? schoolId, string id = "u1", string name = "user")
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, id), new(ClaimTypes.Name, name) };
        if (role is not null) claims.Add(new Claim(ClaimTypes.Role, role));
        if (schoolId is not null) claims.Add(new Claim("schoolId", schoolId));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    private static string[] Visible(TenantScope scope) => scope.ApplySchool(Rows.AsQueryable(), r => r.SchoolId).Select(r => r.Id).ToArray();

    [Fact]
    public void From_reads_role_school_id_and_name()
    {
        var scope = TenantScope.From(Principal("Admin", "sch-a", "id-1", "alice"));
        Assert.Equal(new TenantScope(false, "sch-a", "id-1", "alice", "Admin"), scope);
        Assert.False(scope.IsEmpty);
        Assert.False(scope.IsAllSchools);
    }

    [Fact]
    public void SuperAdmin_sees_every_school_and_is_never_bound_to_a_school_claim()
    {
        var scope = TenantScope.From(Principal("SuperAdmin", "sch-a"));
        Assert.True(scope.IsSuperAdmin);
        Assert.Null(scope.SchoolId);
        Assert.True(scope.IsAllSchools);
        Assert.Equal(Rows.Select(r => r.Id), Visible(scope));
        Assert.True(scope.CanAccess("sch-b"));
        Assert.True(scope.CanAccess(null));
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Staff")]
    [InlineData("SomeFutureRole")]
    [InlineData("superadmin")]
    public void Anyone_else_sees_only_their_own_school(string role)
    {
        var scope = TenantScope.From(Principal(role, "sch-a"));
        Assert.False(scope.IsSuperAdmin);
        Assert.Equal(new[] { "a1", "a2" }, Visible(scope));
        Assert.True(scope.CanAccess("sch-a"));
        Assert.False(scope.CanAccess("sch-b"));
        Assert.False(scope.CanAccess(null));
        Assert.False(scope.CanAccess(""));
        Assert.False(scope.CanAccess("SCH-A"));
    }

    [Theory]
    [InlineData("Admin", null)]
    [InlineData("Staff", "")]
    [InlineData("Staff", "   ")]
    [InlineData(null, null)]
    [InlineData(null, "sch-a")]
    public void A_non_SuperAdmin_without_a_school_sees_nothing(string? role, string? schoolId)
    {
        var scope = TenantScope.From(Principal(role, schoolId));
        if (role is null && schoolId is not null)
        {
            // No role at all is not a SuperAdmin: bound to the school claim like any other school user.
            Assert.Equal(new[] { "a1", "a2" }, Visible(scope));
            return;
        }

        Assert.True(scope.IsEmpty);
        Assert.Empty(Visible(scope));
        Assert.False(scope.CanAccess(null));
        Assert.False(scope.CanAccess(""));
        Assert.False(scope.CanAccess("sch-a"));
        Assert.False(scope.TryNarrow(null, out _));
        Assert.False(scope.TryNarrow("sch-a", out _));
    }

    [Fact]
    public void SuperAdmin_can_narrow_to_one_school()
    {
        var all = TenantScope.From(Principal("SuperAdmin", null));

        Assert.True(all.TryNarrow(null, out var unchanged));
        Assert.Same(all, unchanged);
        Assert.True(all.TryNarrow("  ", out unchanged));
        Assert.Same(all, unchanged);

        Assert.True(all.TryNarrow(" sch-b ", out var narrowed));
        Assert.True(narrowed.IsSuperAdmin);
        Assert.Equal("sch-b", narrowed.SchoolId);
        Assert.False(narrowed.IsAllSchools);
        Assert.Equal(new[] { "b1" }, Visible(narrowed));
        Assert.True(narrowed.CanAccess("sch-b"));
        Assert.False(narrowed.CanAccess("sch-a"));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("sch-a", true)]
    [InlineData(" sch-a ", true)]
    [InlineData("sch-b", false)]
    [InlineData("does-not-exist", false)]
    public void School_users_may_only_name_their_own_school(string? requested, bool allowed)
    {
        var admin = TenantScope.From(Principal("Admin", "sch-a"));
        Assert.Equal(allowed, admin.TryNarrow(requested, out var scope));
        // Whatever the answer, the resulting scope never widens beyond the user's own school.
        Assert.Equal("sch-a", scope.SchoolId);
        Assert.False(scope.IsSuperAdmin);
    }

    [Fact]
    public void ApplySchool_parameterizes_the_school_id_per_scope()
    {
        // Two scopes built from the same expression must not share the captured value.
        var a = TenantScope.From(Principal("Staff", "sch-a"));
        var b = TenantScope.From(Principal("Staff", "sch-b"));
        Assert.Equal(new[] { "a1", "a2" }, Visible(a));
        Assert.Equal(new[] { "b1" }, Visible(b));
    }

    [Fact]
    public void UserActor_scope_matches_the_principal_scope()
    {
        foreach (var (role, school) in new[] { ("SuperAdmin", (string?)null), ("Admin", "sch-a"), ("Staff", "sch-b"), ("Admin", null) })
        {
            var principal = Principal(role, school);
            Assert.Equal(TenantScope.From(principal), UserActor.FromPrincipal(principal).Scope);
        }
    }
}
