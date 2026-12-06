using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;

namespace SchoolFeeBackend.Tests.Integration;

[Collection(ApiCollection.Name)]
public class PaymentTests
{
    private readonly ApiFactory _factory;

    public PaymentTests(ApiFactory factory) => _factory = factory;

    /// <summary>A fresh student with at least one overdue charge, so payments reduce the due-to-date balance.</summary>
    private async Task<string> CreateStudentWithArrearsAsync()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 1000, "2020-01-10");
        return studentId;
    }

    [Fact]
    public async Task Payment_is_allocated_oldest_first_and_reduces_balance()
    {
        var studentId = await CreateStudentWithArrearsAsync();
        var before = await GetFeeStatusAsync(_factory.Staff, studentId);
        var ledgerBefore = await GetLedgerAsync(_factory.Staff, studentId);

        var payment = await CreatePaymentAsync(_factory.Staff, studentId, 700);

        Assert.Equal("Active", payment.GetProperty("status").GetString());
        Assert.Equal(700m, payment.GetProperty("amountReceived").GetDecimal());
        // ReceivedBy is the authenticated user, not the client-supplied name.
        Assert.Equal(ApiFactory.StaffUser, payment.GetProperty("receivedBy").GetString());
        Assert.StartsWith("RPS-", payment.GetProperty("receiptNo").GetString());

        var allocations = payment.GetProperty("allocations").EnumerateArray().ToList();
        Assert.Equal(700m, allocations.Sum(a => a.GetProperty("amountApplied").GetDecimal()));
        // The oldest charge (the 2020 one, 1000) absorbs the whole payment.
        var oldest = ledgerBefore.ActiveCharges.OrderBy(c => c.DueDate).First();
        var allocation = Assert.Single(allocations);
        Assert.Equal(oldest.Id, allocation.GetProperty("studentChargeId").GetString());

        var after = await GetFeeStatusAsync(_factory.Staff, studentId);
        Assert.Equal(before.TotalDue, after.TotalDue);
        Assert.Equal(before.Balance - 700m, after.Balance);
        Assert.Equal(before.TotalPaid + 700m, after.TotalPaid);
    }

    [Fact]
    public async Task Payment_spans_multiple_charges_without_exceeding_any()
    {
        var studentId = await CreateStudentWithArrearsAsync();
        var payment = await CreatePaymentAsync(_factory.Admin, studentId, 1800);

        var ledger = await GetLedgerAsync(_factory.Admin, studentId);
        var amounts = ledger.Charges.ToDictionary(c => c.Id, c => c.Amount);
        var allocations = payment.GetProperty("allocations").EnumerateArray().ToList();

        Assert.True(allocations.Count >= 2);
        Assert.Equal(1800m, allocations.Sum(a => a.GetProperty("amountApplied").GetDecimal()));
        Assert.All(allocations, a => Assert.True(a.GetProperty("amountApplied").GetDecimal() <= amounts[a.GetProperty("studentChargeId").GetString()!]));
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(0)]
    public async Task Non_positive_amount_returns_400(decimal amount)
    {
        var studentId = await CreateStudentWithArrearsAsync();
        var response = await PostPaymentAsync(_factory.Admin, studentId, amount);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty((await GetLedgerAsync(_factory.Admin, studentId)).Payments);
    }

    [Fact]
    public async Task Negative_concession_returns_400()
    {
        var studentId = await CreateStudentWithArrearsAsync();
        var response = await PostPaymentAsync(_factory.Admin, studentId, 100, concession: -50);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Amount_exceeding_total_outstanding_returns_400()
    {
        var studentId = await CreateStudentWithArrearsAsync();
        var outstanding = (await GetLedgerAsync(_factory.Admin, studentId)).TotalOutstanding();

        var response = await PostPaymentAsync(_factory.Admin, studentId, outstanding + 1);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("exceeds the outstanding balance", body);
        Assert.Empty((await GetLedgerAsync(_factory.Admin, studentId)).Payments);

        // Paying exactly the outstanding amount (including upcoming months) is allowed.
        await CreatePaymentAsync(_factory.Admin, studentId, outstanding);
        Assert.Equal(0m, (await GetLedgerAsync(_factory.Admin, studentId)).TotalOutstanding());
        Assert.Equal(0m, (await GetFeeStatusAsync(_factory.Admin, studentId)).Balance);
    }

    [Fact]
    public async Task Amount_plus_concession_exceeding_outstanding_returns_400()
    {
        var studentId = await CreateStudentWithArrearsAsync();
        var outstanding = (await GetLedgerAsync(_factory.Admin, studentId)).TotalOutstanding();

        var response = await PostPaymentAsync(_factory.Admin, studentId, outstanding, concession: 1);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Staff_cannot_give_a_concession()
    {
        var studentId = await CreateStudentWithArrearsAsync();
        var response = await PostPaymentAsync(_factory.Staff, studentId, 100, concession: 50);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty((await GetLedgerAsync(_factory.Admin, studentId)).Payments);
    }

    [Fact]
    public async Task Admin_concession_is_allocated_and_settles_balance()
    {
        var studentId = await CreateStudentWithArrearsAsync();
        var before = await GetFeeStatusAsync(_factory.Admin, studentId);

        var payment = await CreatePaymentAsync(_factory.Admin, studentId, 300, concession: 200);

        Assert.Equal(200m, payment.GetProperty("concessionGiven").GetDecimal());
        Assert.Equal(500m, payment.GetProperty("allocations").EnumerateArray().Sum(a => a.GetProperty("amountApplied").GetDecimal()));
        var after = await GetFeeStatusAsync(_factory.Admin, studentId);
        Assert.Equal(before.Balance - 500m, after.Balance);

        var concessions = await ReadJsonAsync(await _factory.Admin.GetAsync("/api/dashboards/concessions"));
        Assert.Contains(concessions.EnumerateArray(), c => c.GetProperty("id").GetString() == payment.GetProperty("id").GetString() && c.GetProperty("amount").GetDecimal() == 200m);
    }

    [Fact]
    public async Task Void_restores_balance_and_second_void_is_a_no_op()
    {
        var studentId = await CreateStudentWithArrearsAsync();
        var before = await GetFeeStatusAsync(_factory.Admin, studentId);
        var payment = await CreatePaymentAsync(_factory.Staff, studentId, 600);
        var paymentId = payment.GetProperty("id").GetString()!;
        Assert.Equal(before.Balance - 600m, (await GetFeeStatusAsync(_factory.Admin, studentId)).Balance);

        var voidResponse = await _factory.Admin.PostAsJsonAsync($"/api/payments/{paymentId}/void", new { reason = "Entered twice by mistake", changedBy = "spoofed" });
        await AssertStatusAsync(voidResponse, HttpStatusCode.NoContent);

        var voided = await ReadJsonAsync(await _factory.Admin.GetAsync($"/api/payments/{paymentId}"));
        Assert.Equal("Voided", voided.GetProperty("status").GetString());
        var restored = await GetFeeStatusAsync(_factory.Admin, studentId);
        Assert.Equal(before.Balance, restored.Balance);
        Assert.Equal(before.TotalPaid, restored.TotalPaid);

        // Voiding again succeeds but changes nothing and writes no second audit entry.
        var again = await _factory.Admin.PostAsJsonAsync($"/api/payments/{paymentId}/void", new { reason = "Entered twice by mistake", changedBy = "spoofed" });
        await AssertStatusAsync(again, HttpStatusCode.NoContent);
        Assert.Equal(before.Balance, (await GetFeeStatusAsync(_factory.Admin, studentId)).Balance);

        var audit = await _factory.WithDbAsync(db => db.AuditLogEntries
            .Where(e => e.TableName == "payments" && e.RecordId == paymentId && e.Field == "status")
            .ToListAsync());
        var entry = Assert.Single(audit);
        Assert.Equal("Voided", entry.NewValue);
        Assert.Equal(ApiFactory.AdminUser, entry.ChangedBy);

        // The voided amount can be collected again.
        await CreatePaymentAsync(_factory.Staff, studentId, 600);
    }

    [Fact]
    public async Task Void_requires_a_reason()
    {
        var studentId = await CreateStudentWithArrearsAsync();
        var paymentId = (await CreatePaymentAsync(_factory.Admin, studentId, 100)).GetProperty("id").GetString();

        var response = await _factory.Admin.PostAsJsonAsync($"/api/payments/{paymentId}/void", new { reason = "no", changedBy = "x" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Void_of_unknown_payment_returns_404()
    {
        var response = await _factory.Admin.PostAsJsonAsync($"/api/payments/{Guid.NewGuid()}/void", new { reason = "Does not exist", changedBy = "x" });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Receipt_numbers_are_unique_and_increasing()
    {
        var studentId = await CreateStudentWithArrearsAsync();
        var first = (await CreatePaymentAsync(_factory.Staff, studentId, 100)).GetProperty("receiptNo").GetString()!;
        var second = (await CreatePaymentAsync(_factory.Staff, studentId, 100)).GetProperty("receiptNo").GetString()!;

        Assert.NotEqual(first, second);
        Assert.True(int.Parse(second["RPS-".Length..]) > int.Parse(first["RPS-".Length..]));

        var duplicates = await _factory.WithDbAsync(db => db.Payments.GroupBy(p => p.ReceiptNo).Where(g => g.Count() > 1).Select(g => g.Key).ToListAsync());
        Assert.Empty(duplicates);
    }

    [Fact]
    public async Task Concurrent_payments_for_one_student_never_over_allocate()
    {
        var studentId = await CreateStudentWithArrearsAsync();
        var outstanding = (await GetLedgerAsync(_factory.Admin, studentId)).TotalOutstanding();
        // Five concurrent payments of a quarter each: only four fit in the outstanding balance.
        var quarter = Math.Floor(outstanding / 4);
        Assert.True(5 * quarter > outstanding);

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => PostPaymentAsync(_factory.Admin, studentId, quarter)));

        Assert.Equal(4, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.BadRequest));

        var (charges, allocated) = await _factory.WithDbAsync(async db =>
        {
            var c = await db.StudentCharges.Where(x => x.StudentId == studentId).ToDictionaryAsync(x => x.Id, x => x.Amount);
            var a = await db.Payments.Where(p => p.StudentId == studentId && p.Status == "Active")
                .SelectMany(p => p.Allocations)
                .GroupBy(x => x.StudentChargeId)
                .Select(g => new { g.Key, Total = g.Sum(x => x.AmountApplied) })
                .ToDictionaryAsync(x => x.Key, x => x.Total);
            return (c, a);
        });

        Assert.All(allocated, pair => Assert.True(pair.Value <= charges[pair.Key], $"charge {pair.Key}: allocated {pair.Value} > amount {charges[pair.Key]}"));
        Assert.Equal(4 * quarter, allocated.Values.Sum());

        var receipts = await _factory.WithDbAsync(db => db.Payments.Where(p => p.StudentId == studentId).Select(p => p.ReceiptNo).ToListAsync());
        Assert.Equal(receipts.Count, receipts.Distinct().Count());
    }

    [Fact]
    public async Task Concurrent_payments_for_different_students_get_distinct_receipts()
    {
        var students = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => CreateStudentWithArrearsAsync()));

        var responses = await Task.WhenAll(students.Select(id => PostPaymentAsync(_factory.Staff, id, 50)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var receipts = new List<string>();
        foreach (var response in responses)
        {
            receipts.Add((await ReadJsonAsync(response)).GetProperty("receiptNo").GetString()!);
        }

        Assert.Equal(receipts.Count, receipts.Distinct().Count());
    }
}
