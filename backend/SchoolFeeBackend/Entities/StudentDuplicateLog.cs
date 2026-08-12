namespace SchoolFeeBackend.Entities;

public class StudentDuplicateLog
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SchoolId { get; set; } = default!;
    public int AdmissionNo { get; set; }
    public string? StudentName { get; set; }
    public string? FatherName { get; set; }
    public string? MotherName { get; set; }
    public string ErrorMessage { get; set; } = default!;
    public string CreatedAt { get; set; } = DateTime.UtcNow.ToString("o");
}
