namespace SchoolFeeBackend.Entities;

public class ChargeRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SchoolId { get; set; } = default!;
    public string? ClassId { get; set; }
    public string ClassName { get; set; } = default!;
    public string ChargeTypeId { get; set; } = default!;
    public string ChargeTypeName { get; set; } = default!;
    public int MonthIndex { get; set; }
    public decimal Amount { get; set; }
    public bool Mandatory { get; set; }
    public string? Remarks { get; set; }
    public string AcademicYear { get; set; } = default!;
}
