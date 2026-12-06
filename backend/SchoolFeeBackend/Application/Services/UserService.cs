using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Application.Services;

public class UserService
{
    private readonly SchoolFeeContext _db;
    private readonly PasswordService _passwordService;

    public UserService(SchoolFeeContext db, PasswordService passwordService)
    {
        _db = db;
        _passwordService = passwordService;
    }

    /// <summary>
    /// Users the caller may see: a SuperAdmin sees everyone; anyone else only users of their own school (never
    /// SuperAdmins, who belong to no school). Who may call this at all is decided by the endpoint (Admin/SuperAdmin).
    /// </summary>
    public Task<List<UserDto>> GetUsersAsync(TenantScope scope)
    {
        return scope.ApplySchool(_db.AppUsers, u => u.SchoolId)
            .OrderBy(u => u.Username)
            .Select(u => new UserDto(u.Id, u.SchoolId, u.Username, u.Role, u.Active, u.LastLogin, u.Remarks)).ToListAsync();
    }

    /// <summary>Creates a user. Admins may only create Staff in their own school (a missing school id means their own school).</summary>
    /// <exception cref="UnauthorizedAccessException">The actor may not create a user with this role/school (see <see cref="UserPermissions"/>).</exception>
    /// <exception cref="ValidationException">Invalid username, role, school or password.</exception>
    public async Task<UserDto> CreateUserAsync(UserCreateRequest request, UserActor actor)
    {
        var normalizedUsername = request.Username.Trim();
        var role = request.Role.Trim();
        var schoolId = NormalizeSchoolId(actor, role, request.SchoolId);
        await EnsureCanAssignAsync(actor, role, schoolId);

        if (string.IsNullOrWhiteSpace(normalizedUsername) || normalizedUsername.Length < 3)
        {
            throw new ValidationException("Username must be at least 3 characters long.");
        }

        var strengthError = PasswordService.GetStrengthError(request.Password);
        if (strengthError is not null)
        {
            throw new ValidationException(strengthError);
        }

        var existingUser = await _db.AppUsers.AnyAsync(u => u.Username == normalizedUsername);
        if (existingUser)
        {
            throw new ValidationException("A user with that username already exists.");
        }

        var user = new AppUser
        {
            Username = normalizedUsername,
            Role = role,
            SchoolId = schoolId,
            Password = _passwordService.HashPassword(request.Password!),
            Remarks = request.Remarks,
            Active = true,
            LastLogin = null,
        };

        _db.AppUsers.Add(user);
        _db.AuditLogEntries.Add(Audit(user, "Created", null, user.Username, actor.Username, "User created"));
        await _db.SaveChangesAsync();
        return ToDto(user);
    }

    /// <summary>
    /// Changes a user's role, school and remarks. A role or school change rotates the user's security stamp (in
    /// SchoolFeeContext.SaveChanges), which logs out all of their sessions. Every changed field is audited.
    /// </summary>
    /// <returns>The updated user, or null when no user has this id or it is outside the actor's school (not visible).</returns>
    /// <exception cref="UnauthorizedAccessException">The actor may not manage this user, or may not give it the requested role/school.</exception>
    /// <exception cref="ValidationException">
    /// Changing your own role/school, demoting the last active SuperAdmin, or an invalid role/school. The first member
    /// name of <see cref="ValidationException.ValidationResult"/> is the request field ("role", "schoolId") or "general".
    /// </exception>
    public async Task<UserDto?> UpdateUserAsync(string id, UserUpdateRequest request, UserActor actor)
    {
        var user = await FindVisibleAsync(id, actor);
        if (user is null) return null;

        var role = (request.Role ?? string.Empty).Trim();
        var schoolId = NormalizeSchoolId(actor, role, request.SchoolId);
        var remarks = string.IsNullOrWhiteSpace(request.Remarks) ? null : request.Remarks.Trim();

        if (user.Id == actor.UserId)
        {
            if (role != user.Role) throw Invalid("general", "You cannot change your own role.");
            if (schoolId != user.SchoolId) throw Invalid("general", "You cannot change your own school.");
        }

        EnsureCanManage(actor, user);
        await EnsureCanAssignAsync(actor, role, schoolId);

        var oldRole = user.Role;
        var oldSchoolId = user.SchoolId;
        var oldRemarks = user.Remarks;
        if (role == oldRole && schoolId == oldSchoolId && remarks == oldRemarks)
        {
            return ToDto(user);
        }

        // Joins a caller's transaction if there is one (the advisory lock is then held until that transaction ends).
        await using var transaction = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync() : null;
        if (oldRole == UserPermissions.SuperAdmin && role != UserPermissions.SuperAdmin)
        {
            await EnsureNotLastActiveSuperAdminAsync(user, "demote");
        }

        user.Role = role;
        user.SchoolId = schoolId;
        user.Remarks = remarks;
        if (role != oldRole) _db.AuditLogEntries.Add(Audit(user, "Role", oldRole, role, actor.Username, "User role changed"));
        if (schoolId != oldSchoolId)
        {
            var schoolChange = Audit(user, "SchoolId", oldSchoolId, schoolId, actor.Username, "User school changed");
            // A move between two schools names both of them, so neither school's Admin may see it: keep it SuperAdmin-only.
            if (oldSchoolId is not null && schoolId is not null) schoolChange.SchoolId = string.Empty;
            _db.AuditLogEntries.Add(schoolChange);
        }
        if (remarks != oldRemarks) _db.AuditLogEntries.Add(Audit(user, "Remarks", oldRemarks, remarks, actor.Username, "User remarks changed"));
        await _db.SaveChangesAsync();
        if (transaction is not null) await transaction.CommitAsync();
        return ToDto(user);
    }

    /// <summary>Activates or deactivates a user. Deactivation rotates the user's security stamp (logs out every session).</summary>
    /// <exception cref="UnauthorizedAccessException">The actor may not manage this user.</exception>
    /// <exception cref="ValidationException">Deactivating yourself or the last active SuperAdmin.</exception>
    public async Task<bool> SetActiveAsync(string id, bool active, UserActor actor)
    {
        var user = await FindVisibleAsync(id, actor);
        if (user is null) return false;

        if (!active && user.Id == actor.UserId)
        {
            throw Invalid("general", "You cannot deactivate your own account.");
        }

        EnsureCanManage(actor, user);

        if (user.Active == active)
        {
            return true;
        }

        // Joins a caller's transaction if there is one (the advisory lock is then held until that transaction ends).
        await using var transaction = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync() : null;
        if (!active)
        {
            await EnsureNotLastActiveSuperAdminAsync(user, "deactivate");
        }

        user.Active = active;
        _db.AuditLogEntries.Add(Audit(user, "Active", (!active).ToString(), active.ToString(), actor.Username, "User activation changed"));
        await _db.SaveChangesAsync();
        if (transaction is not null) await transaction.CommitAsync();
        return true;
    }

    /// <exception cref="UnauthorizedAccessException">The actor may not manage this user.</exception>
    /// <exception cref="ValidationException">Deleting yourself or the last active SuperAdmin.</exception>
    public async Task<bool> DeleteUserAsync(string id, UserActor actor)
    {
        var user = await FindVisibleAsync(id, actor);
        if (user is null) return false;

        if (user.Id == actor.UserId)
        {
            throw Invalid("general", "You cannot delete your own account.");
        }

        EnsureCanManage(actor, user);

        // Joins a caller's transaction if there is one (the advisory lock is then held until that transaction ends).
        await using var transaction = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync() : null;
        await EnsureNotLastActiveSuperAdminAsync(user, "delete");

        _db.AppUsers.Remove(user);
        _db.AuditLogEntries.Add(Audit(user, "Deleted", user.Username, null, actor.Username, "User deleted"));
        await _db.SaveChangesAsync();
        if (transaction is not null) await transaction.CommitAsync();
        return true;
    }

    /// <summary>
    /// Sets a new password for another user (administrator reset), subject to <see cref="UserPermissions.CanManage"/>
    /// (SuperAdmin: any user; Admin: Staff of their own school). Rotates the user's security stamp, so all of their
    /// sessions are logged out.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">The actor may not manage this user.</exception>
    /// <exception cref="ValidationException">The new password does not meet the password policy.</exception>
    public async Task<bool> ResetPasswordAsync(string id, string newPassword, UserActor actor)
    {
        var user = await FindVisibleAsync(id, actor);
        if (user is null) return false;

        EnsureCanManage(actor, user);

        var strengthError = PasswordService.GetStrengthError(newPassword);
        if (strengthError is not null)
        {
            throw new ValidationException(strengthError);
        }

        user.Password = _passwordService.HashPassword(newPassword);
        user.SecurityStamp = AppUser.NewSecurityStamp();
        // Never record password values (not even hashes) in the audit log.
        _db.AuditLogEntries.Add(Audit(user, "Password", null, null, actor.Username, "Password reset by an administrator"));
        await _db.SaveChangesAsync();
        return true;
    }

    /// <summary>
    /// Throws when <paramref name="user"/> is the only active SuperAdmin. Call inside a transaction before deactivating,
    /// deleting or demoting a user: it takes a transaction-scoped advisory lock so concurrent calls cannot both pass.
    /// </summary>
    public async Task EnsureNotLastActiveSuperAdminAsync(AppUser user, string action)
    {
        if (user.Role != UserPermissions.SuperAdmin || !user.Active)
        {
            return;
        }

        // Serializes changes that could remove the last active SuperAdmin (two SuperAdmins deactivating each other at once).
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7301202601)");
        var otherActiveSuperAdmins = await _db.AppUsers.CountAsync(u => u.Role == "SuperAdmin" && u.Active && u.Id != user.Id);
        if (otherActiveSuperAdmins == 0)
        {
            throw new ValidationException($"You cannot {action} the last active SuperAdmin.");
        }
    }

    /// <summary>
    /// SuperAdmin accounts never belong to a school. For other roles a blank school id means "the Admin's own school"
    /// when the actor is an Admin (an Admin can only ever assign their own school), otherwise "none".
    /// </summary>
    private static string? NormalizeSchoolId(UserActor actor, string role, string? schoolId)
    {
        if (role == UserPermissions.SuperAdmin) return null;
        var normalized = string.IsNullOrWhiteSpace(schoolId) ? null : schoolId.Trim();
        return normalized ?? (actor.Role == UserPermissions.Admin ? actor.SchoolId : null);
    }

    /// <summary>
    /// The user with this id if the actor may see it at all (SuperAdmin: anyone; others: users of their own school), else
    /// null, so a user of another school - or a SuperAdmin - is reported as not found (404) rather than forbidden (403).
    /// </summary>
    private async Task<AppUser?> FindVisibleAsync(string id, UserActor actor)
    {
        var user = await _db.AppUsers.FindAsync(id);
        return user is not null && actor.Scope.CanAccess(user.SchoolId) ? user : null;
    }

    /// <summary>The actor may touch this existing user (judged on its current role and school).</summary>
    private static void EnsureCanManage(UserActor actor, AppUser user)
    {
        if (!UserPermissions.CanManage(actor, user.Role, user.SchoolId))
        {
            throw new UnauthorizedAccessException();
        }
    }

    /// <summary>
    /// Validates a role/school a user is about to get (by create or edit) and checks that the actor may assign it.
    /// Order: unknown role (400) -> permission (403, so nothing about other schools leaks) -> school required/exists (400).
    /// </summary>
    private async Task EnsureCanAssignAsync(UserActor actor, string role, string? schoolId)
    {
        if (!UserPermissions.IsKnownRole(role))
        {
            throw Invalid("role", "Role must be one of SuperAdmin, Admin, or Staff.");
        }

        if (!UserPermissions.CanManage(actor, role, schoolId))
        {
            throw new UnauthorizedAccessException();
        }

        // Non-SuperAdmin accounts must belong to an existing school: a missing school id is treated as "all schools" downstream.
        if (schoolId is null && role != UserPermissions.SuperAdmin)
        {
            throw Invalid("schoolId", "A school must be selected for Admin and Staff users.");
        }

        if (schoolId is not null && !await _db.Schools.AnyAsync(s => s.Id == schoolId))
        {
            throw Invalid("schoolId", "The selected school does not exist.");
        }
    }

    private static ValidationException Invalid(string field, string message)
        => new(new ValidationResult(message, new[] { field }), null, null);

    private static UserDto ToDto(AppUser user) => new(user.Id, user.SchoolId, user.Username, user.Role, user.Active, user.LastLogin, user.Remarks);

    private static AuditLogEntry Audit(AppUser user, string field, string? oldValue, string? newValue, string? actorUsername, string reason) => new()
    {
        SchoolId = user.SchoolId ?? string.Empty,
        TableName = "AppUser",
        RecordId = user.Id,
        Field = field,
        OldValue = oldValue,
        NewValue = newValue,
        ChangedBy = string.IsNullOrWhiteSpace(actorUsername) ? "System" : actorUsername,
        ChangedAt = DateTime.UtcNow.ToString("o"),
        Reason = reason,
    };
}
