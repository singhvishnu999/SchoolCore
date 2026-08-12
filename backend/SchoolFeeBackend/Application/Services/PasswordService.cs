using BCrypt.Net;

namespace SchoolFeeBackend.Application.Services;

public sealed class PasswordService
{
    // Work factor (cost). 12 is a reasonable default for BCrypt (adjust if needed).
    private const int WorkFactor = 12;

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
}
