using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Dtos;

// Same JSON fields as the Student entity the student endpoints returned before (frontend type `Student`).
public record StudentDto(
    string Id,
    string SchoolId,
    int AdmissionNo,
    string Name,
    string ClassId,
    string ClassName,
    DateOnly? Dob,
    string? FatherName,
    string? MotherName,
    string? Gender,
    string? Address,
    string? Village,
    string? ContactNo,
    bool TransportOpted,
    string? TransportArea,
    decimal? AdmissionFee,
    string? PreviousSchool,
    string? TcNumber,
    bool BirthCertificateSubmitted,
    bool AadhaarSubmitted,
    string? Remarks,
    DateOnly? AdmissionDate,
    string Status)
{
    public static StudentDto From(Student s) => new(
        s.Id,
        s.SchoolId,
        s.AdmissionNo,
        s.Name,
        s.ClassId,
        s.ClassName,
        s.Dob,
        s.FatherName,
        s.MotherName,
        s.Gender,
        s.Address,
        s.Village,
        s.ContactNo,
        s.TransportOpted,
        s.TransportArea,
        s.AdmissionFee,
        s.PreviousSchool,
        s.TcNumber,
        s.BirthCertificateSubmitted,
        s.AadhaarSubmitted,
        s.Remarks,
        s.AdmissionDate,
        s.Status);
}

// Response of POST /api/students/import. DryRun is additive: true when nothing was saved because ?dryRun=true.
public record ImportResult(int ImportedCount, int FailedCount, IEnumerable<string> Errors, bool DryRun = false);
