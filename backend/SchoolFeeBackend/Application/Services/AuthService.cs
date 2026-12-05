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
        var user = await _db.AppUsers.FirstOrDefaultAsync(u => u.Username == normalizedUsername);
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

        var schoolName = string.Empty;
        if (user.SchoolId is not null)
        {
            var school = await _db.Schools.FindAsync(user.SchoolId);
            schoolName = school?.Name ?? string.Empty;
        }

        var token = GenerateJwt(user);
        var authUser = new AuthUserDto(user.Id, user.Username, user.Role, user.SchoolId, string.IsNullOrEmpty(schoolName) ? null : schoolName);
        return new LoginResponse(token, authUser);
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

    private string GenerateJwt(AppUser user)
    {
        var claims = new List<Claim>
        {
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
