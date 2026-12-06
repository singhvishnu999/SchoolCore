namespace SchoolFeeBackend.Entities;

/// <summary>A single JWT (by its jti claim) that was explicitly revoked, e.g. by logging out. Kept until the token expires.</summary>
public class RevokedToken
{
    public string Jti { get; set; } = default!;
    public DateTime ExpiresAt { get; set; }
}
