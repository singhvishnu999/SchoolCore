using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

[Collection(ApiCollection.Name)]
public class SchoolDeleteTests
{
    private readonly ApiFactory _factory;

    public SchoolDeleteTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task School_with_payments_cannot_be_deleted_and_nothing_is_removed()
    {
        var schoolId = await CreateSchoolAsync(_factory);
        var classId = await CreateClassAsync(_factory, schoolId);
        var (studentId, _) = await CreateTestStudentAsync(_factory.SuperAdmin, classId, schoolId: schoolId);
        await AddChargeAsync(_factory.SuperAdmin, studentId, 500, "2020-01-01");
        var paymentId = (await CreatePaymentAsync(_factory.SuperAdmin, studentId, 200)).GetProperty("id").GetString();
        // Voided payments are financial records too.
        await AssertStatusAsync(await _factory.SuperAdmin.PostAsJsonAsync($"/api/payments/{paymentId}/void", new { reason = "Voided for the test", changedBy = "x" }), HttpStatusCode.NoContent);

        var response = await _factory.SuperAdmin.DeleteAsync($"/api/schools/{schoolId}");

        await AssertStatusAsync(response, HttpStatusCode.Conflict);
        Assert.Contains("payment", (await ReadJsonAsync(response)).GetProperty("message").GetString());
        var (school, students, charges, payments, allocations) = await _factory.WithDbAsync(async db => (
            await db.Schools.CountAsync(s => s.Id == schoolId),
            await db.Students.CountAsync(s => s.SchoolId == schoolId),
            await db.StudentCharges.CountAsync(c => c.StudentId == studentId),
            await db.Payments.CountAsync(p => p.Id == paymentId),
            await db.PaymentAllocations.CountAsync(a => a.PaymentId == paymentId)));
        Assert.Equal(1, school);
        Assert.Equal(1, students);
        Assert.True(charges > 0);
        Assert.Equal(1, payments);
        Assert.True(allocations > 0);
    }

    [Fact]
    public async Task School_without_payments_can_still_be_deleted()
    {
        var schoolId = await CreateSchoolAsync(_factory);
        var classId = await CreateClassAsync(_factory, schoolId);
        var (studentId, _) = await CreateTestStudentAsync(_factory.SuperAdmin, classId, schoolId: schoolId);
        await AddChargeAsync(_factory.SuperAdmin, studentId, 500, "2020-01-01");

        await AssertStatusAsync(await _factory.SuperAdmin.DeleteAsync($"/api/schools/{schoolId}"), HttpStatusCode.OK);

        var (school, students, charges) = await _factory.WithDbAsync(async db => (
            await db.Schools.CountAsync(s => s.Id == schoolId),
            await db.Students.CountAsync(s => s.SchoolId == schoolId),
            await db.StudentCharges.CountAsync(c => c.StudentId == studentId)));
        Assert.Equal(0, school);
        Assert.Equal(0, students);
        Assert.Equal(0, charges);
    }
}
