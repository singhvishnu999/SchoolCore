using System.Linq.Expressions;
using System.Security.Claims;

namespace SchoolFeeBackend.Application.Services;

/// <summary>
/// The single, fail-closed answer to "which school's data may this caller see or change?", built once per request from
/// the caller's token with <see cref="From"/>. Every service query and by-id check goes through it:
/// <list type="bullet">
/// <item>SuperAdmin: every school. <see cref="SchoolId"/> is null (all schools) unless the request narrowed it to one
/// school with an explicit filter (<see cref="TryNarrow"/>).</item>
/// <item>Anyone else (Admin, Staff, any unknown role): ALWAYS exactly their own school.</item>
/// <item>A non-SuperAdmin without a school sees nothing and may change nothing (the default authorization policy already
/// rejects such tokens; this is defence in depth).</item>
/// </list>
/// Isolation conventions used by the endpoints:
/// <list type="bullet">
/// <item>A record of another school addressed by id (route or body reference) behaves exactly like a record that does not
/// exist (404, or the same 400 a nonexistent reference gets), so other schools' ids are never confirmed.</item>
/// <item>An explicit <c>schoolId</c> query/body parameter is honoured only for a SuperAdmin. For anyone else it must be
/// blank or their own school; any other value is refused with 403, whether or not that school exists.</item>
/// </list>
/// </summary>
public sealed record TenantScope(bool IsSuperAdmin, string? SchoolId, string? UserId, string? Username, string Role)
{
    public const string SchoolIdClaim = "schoolId";

    /// <summary>Builds the scope from the authenticated principal (role, school, id and name claims).</summary>
    public static TenantScope From(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var role = principal.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        var isSuperAdmin = role == UserPermissions.SuperAdmin;
        var schoolId = principal.FindFirstValue(SchoolIdClaim);
        return new TenantScope(
            isSuperAdmin,
            // A SuperAdmin is never bound to a school (they see all); everyone else is bound to their claim, blank = none.
            isSuperAdmin || string.IsNullOrWhiteSpace(schoolId) ? null : schoolId.Trim(),
            principal.FindFirstValue(ClaimTypes.NameIdentifier),
            principal.FindFirstValue(ClaimTypes.Name) ?? principal.Identity?.Name,
            role);
    }

    /// <summary>A non-SuperAdmin without a school: sees nothing, may change nothing.</summary>
    public bool IsEmpty => !IsSuperAdmin && SchoolId is null;

    /// <summary>True when the scope covers every school (an un-narrowed SuperAdmin).</summary>
    public bool IsAllSchools => IsSuperAdmin && SchoolId is null;

    /// <summary>Whether a record that belongs to <paramref name="recordSchoolId"/> is inside this scope.</summary>
    public bool CanAccess(string? recordSchoolId)
    {
        if (IsAllSchools) return true;
        return SchoolId is not null && string.Equals(recordSchoolId, SchoolId, StringComparison.Ordinal);
    }

    /// <summary>Restricts a query to the records inside this scope (all, one school, or none).</summary>
    public IQueryable<T> ApplySchool<T>(IQueryable<T> query, Expression<Func<T, string?>> schoolIdSelector)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(schoolIdSelector);
        if (IsAllSchools) return query;
        if (SchoolId is null) return query.Where(_ => false);

        // Captured in a closure so EF Core sends the school id as a query parameter.
        var schoolId = SchoolId;
        Expression<Func<string?>> value = () => schoolId;
        var predicate = Expression.Lambda<Func<T, bool>>(
            Expression.Equal(schoolIdSelector.Body, value.Body),
            schoolIdSelector.Parameters);
        return query.Where(predicate);
    }

    /// <summary>
    /// Applies an optional, explicit <c>schoolId</c> parameter from the request (query string or body).
    /// SuperAdmin: a non-blank value narrows the scope to that school; blank keeps all schools. Anyone else: blank or
    /// their own school keeps their scope; any other value - or having no school at all - is refused (returns false;
    /// endpoints answer 403). The result never depends on whether the named school exists.
    /// </summary>
    public bool TryNarrow(string? requestedSchoolId, out TenantScope scope)
    {
        scope = this;
        var requested = string.IsNullOrWhiteSpace(requestedSchoolId) ? null : requestedSchoolId.Trim();
        if (IsSuperAdmin)
        {
            if (requested is not null) scope = this with { SchoolId = requested };
            return true;
        }

        if (SchoolId is null) return false;
        return requested is null || string.Equals(requested, SchoolId, StringComparison.Ordinal);
    }
}
