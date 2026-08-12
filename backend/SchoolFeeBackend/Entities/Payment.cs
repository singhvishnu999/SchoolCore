namespace SchoolFeeBackend.Entities;

public class Payment
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SchoolId { get; set; } = default!;
    public string StudentId { get; set; } = default!;
    public string StudentName { get; set; } = default!;
    public int AdmissionNo { get; set; }
    public string ClassName { get; set; } = default!;
    public string ReceiptNo { get; set; } = default!;
    public string PaymentDate { get; set; } = default!;
    public decimal AmountReceived { get; set; }
    public decimal ConcessionGiven { get; set; }
    public string Mode { get; set; } = default!;
    public string ReceivedBy { get; set; } = default!;
    public string? Remarks { get; set; }
    public string Status { get; set; } = "Active";
    public List<PaymentAllocation> Allocations { get; set; } = new();
}
