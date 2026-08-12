namespace SchoolFeeBackend.Entities;

public class TransportFee
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SchoolId { get; set; } = default!;
    public string Area { get; set; } = default!;
    public decimal MonthlyFee { get; set; }
    public string? Notes { get; set; }
}
