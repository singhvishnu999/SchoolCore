using BCrypt.Net;

namespace SchoolFeeBackend.Application.Services;

public sealed class PasswordService
{
    // Work factor (cost). 12 is a reasonable default for BCrypt (adjust if needed).
    private const int WorkFactor = 12;

    public const int MinimumLength = 8;
    public const int MaximumLength = 100;

    public string HashPassword(string password)
    {
        // Use BCrypt to hash the password with a generated salt.
        return BCrypt.Net.BCrypt.HashPassword(password, workFactor: WorkFactor);
    }

    public bool VerifyPassword(string password, string? storedHash)
    {
        if (string.IsNullOrWhiteSpace(storedHash)) return false;

        try
        {
            return BCrypt.Net.BCrypt.Verify(password, storedHash);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// The password policy for every account (user creation, change and reset): 8-100 characters with at least one
    /// uppercase letter, one lowercase letter and one digit. Returns a user-facing error message, or null when acceptable.
    /// </summary>
    public static string? GetStrengthError(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < MinimumLength)
        {
            return $"Password must be at least {MinimumLength} characters long.";
        }

        if (password.Length > MaximumLength)
        {
            return $"Password must be at most {MaximumLength} characters long.";
        }

        if (!password.Any(char.IsUpper) || !password.Any(char.IsLower) || !password.Any(char.IsDigit))
        {
            return "Password must include uppercase, lowercase, and numeric characters.";
        }

        return null;
    }
}
