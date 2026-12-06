using System.Security.Claims;

namespace SchoolFeeBackend.Application.Services;

/// <summary>The signed-in user performing a user-management action, as read from their token.</summary>
public sealed record UserActor(string? UserId, string? Username, string? Role, string? SchoolId)
{
    public static UserActor FromPrincipal(ClaimsPrincipal principal) => new(
        principal.FindFirstValue(ClaimTypes.NameIdentifier),
        principal.FindFirstValue(ClaimTypes.Name) ?? principal.Identity?.Name,
        principal.FindFirstValue(ClaimTypes.Role),
        principal.FindFirstValue("schoolId"));

    /// <summary>The actor's tenant scope: which users it may see at all (see <see cref="TenantScope"/>).</summary>
    public TenantScope Scope
    {
        get
        {
            var isSuperAdmin = Role == UserPermissions.SuperAdmin;
            return new TenantScope(isSuperAdmin, isSuperAdmin || string.IsNullOrWhiteSpace(SchoolId) ? null : SchoolId.Trim(), UserId, Username, Role ?? string.Empty);
        }
    }
}

/// <summary>
/// Single source of truth for who may manage which user accounts (create, edit role/school/remarks, reset password,
/// activate/deactivate, delete):
/// <list type="bullet">
/// <item>SuperAdmin: every user, any role and school.</item>
/// <item>Admin: only Staff users of the Admin's own school, and the result must still be a Staff user of that school
/// (an Admin can create Staff and edit their remarks, but never promote them or move them to another school).</item>
/// <item>Staff (and anyone else): nobody.</item>
/// </list>
/// Rules about the actor's own account (cannot change own role/school, deactivate or delete self) and the last active
/// SuperAdmin are business-rule validations enforced by <see cref="UserService"/>, not permissions.
/// </summary>
public static class UserPermissions
{
    public const string SuperAdmin = "SuperAdmin";
    public const string Admin = "Admin";
    public const string Staff = "Staff";

    public static IReadOnlyList<string> Roles { get; } = new[] { SuperAdmin, Admin, Staff };

    /// <summary>Exact (case-sensitive) match against the known roles; callers trim first.</summary>
    public static bool IsKnownRole(string? role) => role is not null && Roles.Contains(role);

    /// <summary>Whether the actor may use user management at all (list users).</summary>
    public static bool CanManageUsers(UserActor actor) => actor.Role is SuperAdmin or Admin;

    /// <summary>
    /// Whether the actor may manage a user account with this role and school. Checked against an existing user's
    /// CURRENT role/school (may the actor touch it at all?) and against the role/school a create or edit would RESULT
    /// in (may the actor produce such an account?).
    /// </summary>
    public static bool CanManage(UserActor actor, string? role, string? schoolId) => actor.Role switch
    {
        SuperAdmin => true,
        Admin => role == Staff && !string.IsNullOrEmpty(actor.SchoolId) && schoolId == actor.SchoolId,
        _ => false,
    };
}
