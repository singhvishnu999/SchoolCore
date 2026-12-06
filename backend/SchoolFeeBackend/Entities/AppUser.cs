namespace SchoolFeeBackend.Entities;

public class AppUser
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string? SchoolId { get; set; }
    public string? Password { get; set; }
    public string Username { get; set; } = default!;
    public string Role { get; set; } = default!;
    public bool Active { get; set; } = true;
    public string? LastLogin { get; set; }
    public string? Remarks { get; set; }

    /// <summary>
    /// Random value embedded in every JWT issued for this user. Changing it invalidates all of the user's existing tokens
    /// (checked on every request). SchoolFeeContext rotates it automatically when the password, role or school changes or
    /// the account is deactivated.
    /// </summary>
    public string SecurityStamp { get; set; } = NewSecurityStamp();

    public static string NewSecurityStamp() => Guid.NewGuid().ToString("N");
}
