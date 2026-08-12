namespace SchoolFeeBackend.Entities;

public class StudentCharge
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SchoolId { get; set; } = default!;
    public string StudentId { get; set; } = default!;
    public string ChargeTypeId { get; set; } = default!;
    public string ChargeTypeName { get; set; } = default!;
    public string? Date { get; set; }
    public string? Description { get; set; }
    public string? Remarks { get; set; }
    public decimal Amount { get; set; }
    public string DueDate { get; set; } = default!;
    public string AcademicYear { get; set; } = default!;
    public string Status { get; set; } = "Active";
}
