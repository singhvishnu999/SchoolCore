using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Dtos;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Application.Services;

public class AuthService
{
    private readonly SchoolFeeContext _db;
    private readonly JwtSettings _jwtSettings;
    private readonly PasswordService _passwordService;

    // Used to spend the same BCrypt cost for unknown usernames, so response time does not reveal which usernames exist.
    private static readonly Lazy<string> DummyPasswordHash = new(() => new PasswordService().HashPassword(Guid.NewGuid().ToString("N")));

    public AuthService(SchoolFeeContext db, JwtSettings jwtSettings, PasswordService passwordService)
    {
        _db = db;
        _jwtSettings = jwtSettings;
        _passwordService = passwordService;
    }

    public async Task<LoginResponse?> LoginAsync(LoginRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
        {
            return null;
        }

        var normalizedUsername = request.Username.Trim();
        // Signing in happens before there is an authenticated user (tenant), so the school filter would hide every
        // account; usernames are unique across all schools.
        var user = await _db.AppUsers.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Username == normalizedUsername);
        if (user is null)
        {
            _passwordService.VerifyPassword(request.Password, DummyPasswordHash.Value);
            _db.AuditLogEntries.Add(new AuditLogEntry
            {
                SchoolId = string.Empty,
                TableName = "AppUser",
                RecordId = normalizedUsername,
                Field = "LoginFailed",
                NewValue = "UnknownUser",
                ChangedBy = normalizedUsername,
                ChangedAt = DateTime.UtcNow.ToString("o"),
                Reason = "Login attempt for unknown username"
            });
            await _db.SaveChangesAsync();
            return null;
        }

        var passwordValid = _passwordService.VerifyPassword(request.Password, user.Password);

        if (!user.Active)
        {
            _db.AuditLogEntries.Add(new AuditLogEntry
            {
                SchoolId = user.SchoolId ?? string.Empty,
                TableName = "AppUser",
                RecordId = user.Id,
                Field = "LoginFailed",
                NewValue = "InactiveUser",
                ChangedBy = user.Username,
                ChangedAt = DateTime.UtcNow.ToString("o"),
                Reason = "Login attempt for inactive account"
            });
            await _db.SaveChangesAsync();
            return null;
        }

        if (!passwordValid && IsLegacyPlaintextMatch(user.Password, request.Password))
        {
            user.Password = _passwordService.HashPassword(request.Password);
            passwordValid = true;
        }

        if (!passwordValid)
        {
            _db.AuditLogEntries.Add(new AuditLogEntry
            {
                SchoolId = user.SchoolId ?? string.Empty,
                TableName = "AppUser",
                RecordId = user.Id,
                Field = "LoginFailed",
                NewValue = "InvalidPassword",
                ChangedBy = user.Username,
                ChangedAt = DateTime.UtcNow.ToString("o"),
                Reason = "Invalid password"
            });
            await _db.SaveChangesAsync();
            return null;
        }

        user.LastLogin = DateTime.UtcNow.ToString("o");
        // The LoginSuccess entry below is the record of this save; the automatic audit trail must not also report the
        // LastLogin update or a legacy plaintext password being re-stored as a hash as a "password change".
        _db.Audit.Skip(user);
        _db.AuditLogEntries.Add(new AuditLogEntry
        {
            SchoolId = user.SchoolId ?? string.Empty,
            TableName = "AppUser",
            RecordId = user.Id,
            Field = "LoginSuccess",
            NewValue = user.LastLogin,
            ChangedBy = user.Username,
            ChangedAt = DateTime.UtcNow.ToString("o"),
            Reason = "Successful login"
        });
        await _db.SaveChangesAsync();

        var token = GenerateJwt(user);
        var authUser = await GetAuthUserAsync(user.Id) ?? throw new InvalidOperationException("The signed-in account could not be loaded.");
        return new LoginResponse(token, authUser);
    }

    /// <summary>The signed-in user's profile (with school name and current academic year), read from the database.</summary>
    public async Task<AuthUserDto?> GetAuthUserAsync(string userId)
    {
        var row = await _db.AppUsers
            // Also called by login, before the request is authenticated (no tenant yet): this reads exactly the
            // account that just proved its password, and its own school (applies to the whole query, subquery included).
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new
            {
                u.Id,
                u.Username,
                u.Role,
                u.SchoolId,
                School = _db.Schools.Where(s => s.Id == u.SchoolId).Select(s => new { s.Name, s.CurrentAcademicYear }).FirstOrDefault(),
            })
            .SingleOrDefaultAsync();
        if (row is null)
        {
            return null;
        }

        var schoolId = string.IsNullOrWhiteSpace(row.SchoolId) ? null : row.SchoolId;
        return new AuthUserDto(
            row.Id,
            row.Username,
            row.Role,
            schoolId,
            string.IsNullOrWhiteSpace(row.School?.Name) ? null : row.School.Name,
            string.IsNullOrWhiteSpace(row.School?.CurrentAcademicYear) ? null : row.School.CurrentAcademicYear);
    }

    /// <summary>
    /// Changes the signed-in user's own password. On success the security stamp is rotated (every other session of the
    /// user is logged out) and a fresh token for the current session is returned in <see cref="ChangePasswordResult.Token"/>.
    /// </summary>
    public async Task<ChangePasswordResult> ChangePasswordAsync(string userId, ChangePasswordRequest request)
    {
        var user = await _db.AppUsers.SingleOrDefaultAsync(u => u.Id == userId);
        if (user is null || !user.Active)
        {
            return ChangePasswordResult.Failed(null, "The account is no longer available.");
        }

        if (string.IsNullOrEmpty(request.CurrentPassword) || !_passwordService.VerifyPassword(request.CurrentPassword, user.Password))
        {
            _db.AuditLogEntries.Add(new AuditLogEntry
            {
                SchoolId = user.SchoolId ?? string.Empty,
                TableName = "AppUser",
                RecordId = user.Id,
                Field = "PasswordChangeFailed",
                ChangedBy = user.Username,
                ChangedAt = DateTime.UtcNow.ToString("o"),
                Reason = "Wrong current password"
            });
            await _db.SaveChangesAsync();
            return ChangePasswordResult.Failed("currentPassword", "The current password is incorrect.");
        }

        var strengthError = PasswordService.GetStrengthError(request.NewPassword);
        if (strengthError is not null)
        {
            return ChangePasswordResult.Failed("newPassword", strengthError);
        }

        if (_passwordService.VerifyPassword(request.NewPassword, user.Password))
        {
            return ChangePasswordResult.Failed("newPassword", "The new password must be different from the current password.");
        }

        user.Password = _passwordService.HashPassword(request.NewPassword);
        user.SecurityStamp = AppUser.NewSecurityStamp();
        // Audited automatically ("Password", no values, "Password changed by the user": the actor is the user).
        await _db.SaveChangesAsync();

        return ChangePasswordResult.Succeeded(GenerateJwt(user));
    }

    /// <summary>
    /// Revokes one token (by jti) until it expires, e.g. on logout; other sessions of the same user stay valid.
    /// Expired revocations are pruned on the way, so the table only ever holds still-valid revoked tokens.
    /// </summary>
    public async Task RevokeTokenAsync(string jti, DateTime expiresAtUtc, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        await _db.RevokedTokens.Where(r => r.ExpiresAt < now).ExecuteDeleteAsync(cancellationToken);

        if (expiresAtUtc <= now || await _db.RevokedTokens.AnyAsync(r => r.Jti == jti, cancellationToken))
        {
            return;
        }

        _db.RevokedTokens.Add(new RevokedToken { Jti = jti, ExpiresAt = DateTime.SpecifyKind(expiresAtUtc, DateTimeKind.Utc) });
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // A concurrent logout with the same token already revoked it.
        }
    }

    private static bool IsLegacyPlaintextMatch(string? storedPassword, string providedPassword)
    {
        // Only a stored value that is not a BCrypt hash may be compared as legacy plaintext; otherwise
        // submitting the stored hash itself as the password would authenticate.
        if (string.IsNullOrWhiteSpace(storedPassword) || storedPassword.StartsWith("$2", StringComparison.Ordinal))
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(storedPassword), Encoding.UTF8.GetBytes(providedPassword));
    }

    /// <summary>Claim carrying <see cref="AppUser.SecurityStamp"/>; tokens whose stamp no longer matches are rejected.</summary>
    public const string SecurityStampClaim = "sstamp";

    private string GenerateJwt(AppUser user)
    {
        var claims = new List<Claim>
        {
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new Claim(SecurityStampClaim, user.SecurityStamp),
            new Claim(JwtRegisteredClaimNames.Sub, user.Id),
            new Claim(JwtRegisteredClaimNames.UniqueName, user.Username),
            new Claim(ClaimTypes.Role, user.Role),
            new Claim(ClaimTypes.NameIdentifier, user.Id),
            new Claim(ClaimTypes.Name, user.Username),
        };

        if (!string.IsNullOrWhiteSpace(user.SchoolId))
        {
            claims.Add(new Claim("schoolId", user.SchoolId));
        }

        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwtSettings.Key)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: _jwtSettings.Issuer,
            audience: _jwtSettings.Audience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(_jwtSettings.ExpireMinutes),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}

public sealed record ChangePasswordResult(bool Success, string? Token, string ErrorKey, string? Error)
{
    public static ChangePasswordResult Succeeded(string token) => new(true, token, string.Empty, null);

    public static ChangePasswordResult Failed(string? key, string error) => new(false, null, key ?? string.Empty, error);
}
