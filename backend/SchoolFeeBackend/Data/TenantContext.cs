using System.Security.Claims;
using SchoolFeeBackend.Application.Services;

namespace SchoolFeeBackend.Data;

/// <summary>
/// Whose data the current unit of work may read, as seen by <see cref="SchoolFeeContext"/>'s global query filters
/// (defence in depth behind the services' explicit <see cref="TenantScope"/> checks), plus who is acting (for the
/// automatic audit trail). Fail-closed: anything that is neither a SuperAdmin nor bound to a school sees nothing.
/// </summary>
public interface ITenantContext
{
    /// <summary>True for a SuperAdmin (or trusted system work): the filters let every school's rows through.</summary>
    bool IsAllSchools { get; }

    /// <summary>The single school whose rows are visible when <see cref="IsAllSchools"/> is false; null = nothing visible.</summary>
    string? SchoolId { get; }

    /// <summary>The acting user's id, if any (used by the audit trail, e.g. own password change vs. admin reset).</summary>
    string? UserId { get; }

    /// <summary>The acting user's username, if any (the audit trail's ChangedBy).</summary>
    string? Username { get; }
}

/// <summary>A tenant that never changes. <see cref="None"/> is the fail-closed default for contexts built without one.</summary>
public sealed record FixedTenantContext(bool IsAllSchools, string? SchoolId, string? UserId = null, string? Username = null) : ITenantContext
{
    /// <summary>Sees nothing.</summary>
    public static FixedTenantContext None { get; } = new(false, null);

    /// <summary>Trusted in-process work (migration/seed tooling, tests): every school. Never derived from a request.</summary>
    public static FixedTenantContext AllSchools { get; } = new(true, null);

    /// <summary>Exactly one school.</summary>
    public static FixedTenantContext ForSchool(string schoolId, string? userId = null, string? username = null) => new(false, schoolId, userId, username);
}

/// <summary>
/// The request-scoped tenant: read live from the authenticated user of the current HTTP request on every access (the
/// DbContext can be created before authentication has run, e.g. by the JWT token-validation hook), with the same rules
/// as <see cref="TenantScope.From"/>: SuperAdmin = all schools, anyone else = their school claim, otherwise nothing.
/// No HTTP request (startup, background work) or an unauthenticated request = nothing, unless trusted code explicitly
/// opts in with <see cref="UseFixed"/> for the lifetime of its DI scope.
/// </summary>
public sealed class HttpTenantContext : ITenantContext
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private ITenantContext? _fixed;
    private ClaimsPrincipal? _cachedPrincipal;
    private TenantScope? _cachedScope;

    public HttpTenantContext(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    /// <summary>
    /// Pins this scope's tenant (e.g. <see cref="FixedTenantContext.AllSchools"/> for trusted background/test work). Only
    /// for code that is not handling a user request; request code relies on the authenticated user.
    /// </summary>
    public void UseFixed(ITenantContext tenant) => _fixed = tenant ?? throw new ArgumentNullException(nameof(tenant));

    public bool IsAllSchools => _fixed?.IsAllSchools ?? Scope?.IsAllSchools ?? false;

    public string? SchoolId => _fixed is not null ? _fixed.SchoolId : Scope is { IsSuperAdmin: false } scope ? scope.SchoolId : null;

    public string? UserId => _fixed is not null ? _fixed.UserId : Scope?.UserId;

    public string? Username => _fixed is not null ? _fixed.Username : Scope?.Username;

    private TenantScope? Scope
    {
        get
        {
            var principal = _httpContextAccessor.HttpContext?.User;
            if (principal?.Identity?.IsAuthenticated != true)
            {
                return null;
            }

            if (!ReferenceEquals(principal, _cachedPrincipal))
            {
                _cachedScope = TenantScope.From(principal);
                _cachedPrincipal = principal;
            }

            return _cachedScope;
        }
    }
}
