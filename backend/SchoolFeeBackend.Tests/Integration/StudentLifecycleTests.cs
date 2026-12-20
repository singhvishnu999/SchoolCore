using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Entities;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>Admission date and status (Active / Left / Alumni) versus the student's generated monthly charges.</summary>
[Collection(ApiCollection.Name)]
public class StudentLifecycleTests
{
    private readonly ApiFactory _factory;

    public StudentLifecycleTests(ApiFactory factory) => _factory = factory;

    private Task<List<StudentCharge>> ChargesAsync(string studentId, string chargeTypeId)
        => _factory.WithDbAsync(db => db.StudentCharges.AsNoTracking()
            .Where(c => c.StudentId == studentId && c.ChargeTypeId == chargeTypeId && c.Status == "Active")
            .OrderBy(c => c.DueDate)
            .ToListAsync());

    private static object Body(int admissionNo, string classId, string status = "Active", string? admissionDate = null, bool transportOpted = false, string? transportArea = null) => new
    {
        admissionNo,
        name = $"Lifecycle Student {admissionNo}",
        classId,
        className = "ignored",
        transportOpted,
        transportArea,
        birthCertificateSubmitted = false,
        aadhaarSubmitted = false,
        fatherName = $"Lifecycle Father {admissionNo}",
        admissionDate,
        status,
    };

    private async Task<string> CreateTransportAreaAsync(decimal monthlyFee)
    {
        var area = $"Lifecycle Route {Guid.NewGuid():N}"[..24];
        var response = await _factory.Admin.PostAsJsonAsync("/api/transport-fees", new { area, monthlyFee });
        await AssertStatusAsync(response, HttpStatusCode.Created);
        return area;
    }

    private async Task<string> CreateAsync(object body)
    {
        var response = await _factory.Admin.PostAsJsonAsync("/api/students", body);
        await AssertStatusAsync(response, HttpStatusCode.Created);
        return (await ReadJsonAsync(response)).GetProperty("id").GetString()!;
    }

    [Fact]
    public async Task Mid_year_admission_is_not_charged_tuition_or_transport_for_months_before_admission()
    {
        var year = await AcademicStartYearAsync(_factory);
        var area = await CreateTransportAreaAsync(300);
        using var frozen = _factory.FreezeClock(Ist(year, 10, 20));

        var studentId = await CreateAsync(Body(NextAdmissionNo(), "cls-nur", admissionDate: $"{year}-10-20", transportOpted: true, transportArea: area));

        var tuition = await ChargesAsync(studentId, "ct-tuition");
        var transport = await ChargesAsync(studentId, "ct-transport");
        // October (the admission month) to March.
        Assert.Equal(6, tuition.Count);
        Assert.Equal($"{year}-10-05", tuition.First().Due());
        Assert.Equal($"{year + 1}-03-05", tuition.Last().Due());
        Assert.Equal(tuition.Select(c => c.Due()), transport.Select(c => c.Due()));
    }

    [Fact]
    public async Task Admission_before_the_academic_year_gets_the_whole_year()
    {
        var year = await AcademicStartYearAsync(_factory);
        using var frozen = _factory.FreezeClock(Ist(year, 10, 20));

        var studentId = await CreateAsync(Body(NextAdmissionNo(), "cls-nur", admissionDate: $"{year - 1}-06-01"));

        Assert.Equal(12, (await ChargesAsync(studentId, "ct-tuition")).Count);
    }

    [Fact]
    public async Task Marking_a_student_Left_removes_future_unpaid_monthly_charges_and_reactivating_restores_them()
    {
        var year = await AcademicStartYearAsync(_factory);
        var area = await CreateTransportAreaAsync(250);
        using var frozen = _factory.FreezeClock(Ist(year, 9, 10));
        var admissionNo = NextAdmissionNo();
        var studentId = await CreateAsync(Body(admissionNo, "cls-nur", transportOpted: true, transportArea: area));
        var tuitionBefore = await ChargesAsync(studentId, "ct-tuition");
        Assert.Equal(12, tuitionBefore.Count);

        // October's tuition is paid in advance: it must survive the status change.
        var october = $"{year}-10-05";
        var ledger = await GetLedgerAsync(_factory.Admin, studentId);
        await CreatePaymentAsync(_factory.Admin, studentId, ledger.ActiveCharges.Where(c => string.CompareOrdinal(c.DueDate, october) <= 0).Sum(c => c.Amount));

        var left = await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}", Body(admissionNo, "cls-nur", status: "Left", transportOpted: true, transportArea: area));
        await AssertStatusAsync(left, HttpStatusCode.OK);

        var tuition = await ChargesAsync(studentId, "ct-tuition");
        Assert.Equal(7, tuition.Count); // April-September (past due) + October (paid)
        Assert.All(tuition, c => Assert.True(string.CompareOrdinal(c.Due(), october) <= 0));
        Assert.Equal(tuitionBefore.Take(7).Select(c => c.Id), tuition.Select(c => c.Id));
        Assert.Equal(7, (await ChargesAsync(studentId, "ct-transport")).Count);
        var audit = await _factory.WithDbAsync(db => db.AuditLogEntries.SingleAsync(a => a.RecordId == studentId && a.Field == "charges"));
        Assert.Equal(ApiFactory.AdminUser, audit.ChangedBy);

        var back = await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}", Body(admissionNo, "cls-nur", transportOpted: true, transportArea: area));
        await AssertStatusAsync(back, HttpStatusCode.OK);

        var restored = await ChargesAsync(studentId, "ct-tuition");
        Assert.Equal(12, restored.Count);
        Assert.Equal(12, restored.Select(c => c.Due()[..7]).Distinct().Count());
        Assert.Equal(12, (await ChargesAsync(studentId, "ct-transport")).Count);
    }

    [Fact]
    public async Task A_student_created_as_Left_or_Alumni_gets_no_monthly_charges()
    {
        var studentId = await CreateAsync(Body(NextAdmissionNo(), "cls-nur", status: "Alumni"));

        Assert.Empty(await ChargesAsync(studentId, "ct-tuition"));
    }

    [Fact]
    public async Task Refused_delete_points_to_a_status_that_exists()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        await CreatePaymentAsync(_factory.Admin, studentId, 100);

        var response = await _factory.Admin.DeleteAsync($"/api/students/{studentId}");

        await AssertStatusAsync(response, HttpStatusCode.Conflict);
        var message = (await ReadJsonAsync(response)).GetProperty("message").GetString()!;
        Assert.Contains("Left", message);
        Assert.DoesNotContain("Inactive", message);
    }
}
