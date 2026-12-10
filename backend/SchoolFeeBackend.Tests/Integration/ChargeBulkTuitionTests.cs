using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

[Collection(ApiCollection.Name)]
public class ChargeBulkTuitionTests
{
    private const long PaymentLockKey = 727_001;

    private readonly ApiFactory _factory;

    public ChargeBulkTuitionTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Two_simultaneous_bulk_runs_charge_each_student_once()
    {
        var classId = await CreateClassAsync(_factory);
        await CreateFeeStructureAsync(_factory.Admin, classId, 900);
        var students = new[] { (await CreateTestStudentAsync(_factory.Admin, classId)).Id, (await CreateTestStudentAsync(_factory.Admin, classId)).Id };
        var body = new { classId, academicYear = "2031-32", monthIndex = 1 };

        // Start both runs together (e.g. a double-clicked Generate button) behind a held ledger lock.
        Task<HttpResponseMessage>[] runs;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SchoolFeeContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock({0})", PaymentLockKey);
            runs = new[]
            {
                _factory.Admin.PostAsJsonAsync("/api/students/bulk-monthly-tuition", body),
                _factory.Admin.PostAsJsonAsync("/api/students/bulk-monthly-tuition", body),
            };
            await Task.Delay(1000);
            await transaction.CommitAsync();
        }

        var created = 0;
        foreach (var response in await Task.WhenAll(runs))
        {
            await AssertStatusAsync(response, HttpStatusCode.OK);
            created += (await ReadJsonAsync(response)).GetProperty("createdCount").GetInt32();
        }

        Assert.Equal(2, created);
        var charges = await _factory.WithDbAsync(db => db.StudentCharges
            .Where(c => students.Contains(c.StudentId) && c.ChargeTypeId == "ct-tuition" && c.DueDate == new DateOnly(2031, 4, 5))
            .Select(c => c.StudentId)
            .ToListAsync());
        Assert.Equal(students.OrderBy(s => s), charges.OrderBy(s => s));
    }
}
