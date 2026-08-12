namespace SchoolFeeBackend.Entities;

public class PaymentAllocation
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string PaymentId { get; set; } = default!;
    public string StudentChargeId { get; set; } = default!;
    public string ChargeTypeName { get; set; } = default!;
    public decimal AmountApplied { get; set; }
}
