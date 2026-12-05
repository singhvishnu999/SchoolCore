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

    public Task<List<UserDto>> GetUsersAsync(string? requesterRole, string? requesterSchoolId)
    {
        var query = _db.AppUsers.AsQueryable();
        if (requesterRole == "Admin")
        {
            query = query.Where(u => u.SchoolId == requesterSchoolId);
        }

        return query.Select(u => new UserDto(u.Id, u.SchoolId, u.Username, u.Role, u.Active, u.LastLogin, u.Remarks)).ToListAsync();
    }

    public async Task<UserDto> CreateUserAsync(UserCreateRequest request)
    {
        var normalizedUsername = request.Username.Trim();
        var normalizedRole = request.Role.Trim();
        if (string.IsNullOrWhiteSpace(normalizedUsername) || normalizedUsername.Length < 3)
        {
            throw new ValidationException("Username must be at least 3 characters long.");
        }

        if (!new[] { "SuperAdmin", "Admin", "Staff" }.Contains(normalizedRole))
        {
            throw new ValidationException("Role must be one of SuperAdmin, Admin, or Staff.");
        }

        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
        {
            throw new ValidationException("Password must be at least 8 characters long.");
        }

        if (!ContainsUppercase(request.Password) || !ContainsLowercase(request.Password) || !ContainsDigit(request.Password))
        {
            throw new ValidationException("Password must include uppercase, lowercase, and numeric characters.");
        }

        // Non-SuperAdmin accounts must belong to an existing school: a missing school id is treated as "all schools" downstream.
        var schoolId = string.IsNullOrWhiteSpace(request.SchoolId) ? null : request.SchoolId.Trim();
        if (schoolId is null && normalizedRole != "SuperAdmin")
        {
            throw new ValidationException("A school must be selected for Admin and Staff users.");
        }

        if (schoolId is not null && !await _db.Schools.AnyAsync(s => s.Id == schoolId))
        {
            throw new ValidationException("The selected school does not exist.");
        }

        var existingUser = await _db.AppUsers.AnyAsync(u => u.Username == normalizedUsername);
        if (existingUser)
        {
            throw new ValidationException("A user with that username already exists.");
        }

        var user = new AppUser
        {
            Username = normalizedUsername,
            Role = normalizedRole,
            SchoolId = schoolId,
            Password = _passwordService.HashPassword(request.Password),
            Remarks = request.Remarks,
            Active = true,
            LastLogin = null,
        };

        _db.AppUsers.Add(user);
        await _db.SaveChangesAsync();
        _db.AuditLogEntries.Add(new AuditLogEntry
        {
            SchoolId = schoolId ?? string.Empty,
            TableName = "AppUser",
            RecordId = user.Id,
            Field = "Created",
            NewValue = user.Username,
            ChangedBy = user.Username,
            ChangedAt = DateTime.UtcNow.ToString("o"),
            Reason = "User created"
        });
        await _db.SaveChangesAsync();
        return new UserDto(user.Id, user.SchoolId, user.Username, user.Role, user.Active, user.LastLogin, user.Remarks);
    }

    private static bool ContainsUppercase(string value) => value.Any(char.IsUpper);
    private static bool ContainsLowercase(string value) => value.Any(char.IsLower);
    private static bool ContainsDigit(string value) => value.Any(char.IsDigit);

    public async Task<bool> SetActiveAsync(string id, bool active, string? requesterRole = null, string? requesterSchoolId = null)
    {
        var user = await _db.AppUsers.FindAsync(id);
        if (user is null) return false;

        if (requesterRole == "Admin" && user.SchoolId != requesterSchoolId)
        {
            throw new UnauthorizedAccessException();
        }

        if (user.Role == "SuperAdmin" && requesterRole != "SuperAdmin")
        {
            throw new UnauthorizedAccessException();
        }

        user.Active = active;
        _db.AuditLogEntries.Add(new AuditLogEntry
        {
            SchoolId = user.SchoolId ?? string.Empty,
            TableName = "AppUser",
            RecordId = user.Id,
            Field = "Active",
            OldValue = (!active).ToString(),
            NewValue = active.ToString(),
            ChangedBy = requesterRole ?? "System",
            ChangedAt = DateTime.UtcNow.ToString("o"),
            Reason = "User activation changed"
        });
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteUserAsync(string id, string? requesterRole = null, string? requesterSchoolId = null)
    {
        var user = await _db.AppUsers.FindAsync(id);
        if (user is null) return false;

        if (requesterRole == "Admin" && user.SchoolId != requesterSchoolId)
        {
            throw new UnauthorizedAccessException();
        }

        if (user.Role == "SuperAdmin" && requesterRole != "SuperAdmin")
        {
            throw new UnauthorizedAccessException();
        }

        _db.AppUsers.Remove(user);
        _db.AuditLogEntries.Add(new AuditLogEntry
        {
            SchoolId = user.SchoolId ?? string.Empty,
            TableName = "AppUser",
            RecordId = user.Id,
            Field = "Deleted",
            OldValue = user.Username,
            ChangedBy = requesterRole ?? "System",
            ChangedAt = DateTime.UtcNow.ToString("o"),
            Reason = "User deleted"
        });
        await _db.SaveChangesAsync();
        return true;
    }

}

