namespace SchoolFeeBackend.Application.Services;

public class JwtSettings
{
    public string Key { get; set; } = string.Empty;
    public string Issuer { get; set; } = "rohtas-erp";
    public string Audience { get; set; } = "rohtas-erp-users";
    public int ExpireMinutes { get; set; } = 720;
}
