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
}
