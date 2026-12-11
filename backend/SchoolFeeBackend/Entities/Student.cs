namespace SchoolFeeBackend.Entities;

public class Student
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SchoolId { get; set; } = default!;
    public int AdmissionNo { get; set; }
    public string Name { get; set; } = default!;
    public string ClassId { get; set; } = default!;
    public string ClassName { get; set; } = default!;
    // Calendar dates (PostgreSQL date), "yyyy-MM-dd" in the API.
    public DateOnly? Dob { get; set; }
    public string? FatherName { get; set; }
    public string? MotherName { get; set; }
    public string? Gender { get; set; }
    public string? Address { get; set; }
    public string? Village { get; set; }
    public string? ContactNo { get; set; }
    public bool TransportOpted { get; set; }
    public string? TransportArea { get; set; }
    public decimal? AdmissionFee { get; set; }
    public string? PreviousSchool { get; set; }
    public string? TcNumber { get; set; }
    public bool BirthCertificateSubmitted { get; set; }
    public bool AadhaarSubmitted { get; set; }
    public string? Remarks { get; set; }
    public DateOnly? AdmissionDate { get; set; }
    public string Status { get; set; } = "Active";
}
