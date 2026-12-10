namespace SchoolFeeBackend.Entities;

public class School
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = default!;
    public string? Address { get; set; }
    public string? DirectorName { get; set; }
    public string? DirectorPhone { get; set; }
    public string? PrincipalName { get; set; }
    public string? PrincipalPhone { get; set; }
    public string? Location { get; set; }
    public string? Email { get; set; }
    public int AcademicYearStartMonth { get; set; }
    public string CurrentAcademicYear { get; set; } = default!;
    public string Status { get; set; } = "Active";

    /// <summary>Receipt number prefix, 2-6 of A-Z/0-9, unique across schools (receipts are "{prefix}-{number:D5}").</summary>
    public string ReceiptPrefix { get; set; } = default!;
}
