namespace SchoolFeeBackend.Entities;

public class FeeStructure
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SchoolId { get; set; } = default!;
    public string ClassId { get; set; } = default!;
    public string ClassName { get; set; } = default!;
    public decimal MonthlyTuitionFee { get; set; }
    public string? Notes { get; set; }
}
