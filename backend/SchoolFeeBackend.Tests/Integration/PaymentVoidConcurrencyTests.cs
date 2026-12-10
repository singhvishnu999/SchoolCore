using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;

namespace SchoolFeeBackend.Tests.Integration;

[Collection(ApiCollection.Name)]
public class PaymentVoidConcurrencyTests
{
    private const long PaymentLockKey = 727_001;

    private readonly ApiFactory _factory;

    public PaymentVoidConcurrencyTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Concurrent_voids_of_one_payment_write_a_single_audit_entry()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 800, "2000-01-01");
        var paymentId = (await CreatePaymentAsync(_factory.Admin, studentId, 800)).GetProperty("id").GetString()!;

        // Line the voids up behind a held payment lock so they all start while the payment is still Active.
        Task<HttpResponseMessage>[] voids;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SchoolFeeContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock({0})", PaymentLockKey);
            voids = Enumerable.Range(0, 3)
                .Select(_ => _factory.Admin.PostAsJsonAsync($"/api/payments/{paymentId}/void", new { reason = "Duplicate entry at counter", changedBy = "x" }))
                .ToArray();
            await Task.Delay(1000);
            await transaction.CommitAsync();
        }

        foreach (var response in await Task.WhenAll(voids))
        {
            await AssertStatusAsync(response, HttpStatusCode.NoContent);
        }

        var audit = await _factory.WithDbAsync(db => db.AuditLogEntries
            .Where(e => e.TableName == "payments" && e.RecordId == paymentId && e.Field == "status")
            .ToListAsync());
        Assert.Single(audit);
        Assert.Empty((await GetLedgerAsync(_factory.Admin, studentId)).AppliedByCharge());
    }
}
