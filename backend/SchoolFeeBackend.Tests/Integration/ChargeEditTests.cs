using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Entities;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>
/// Editing or deleting a charge is checked against what is already allocated to it, so it must be serialized with
/// payment creation (an in-flight payment would otherwise be invisible to the check), and it is audited.
/// </summary>
[Collection(ApiCollection.Name)]
public class ChargeEditTests
{
    private const long PaymentLockKey = 727_001;

    private readonly ApiFactory _factory;

    public ChargeEditTests(ApiFactory factory) => _factory = factory;

    /// <summary>
    /// Plays a payment that is mid-flight: holds the payment lock and has allocated <paramref name="amount"/> to the
    /// charge, uncommitted. <paramref name="whileInFlight"/> runs before the payment commits.
    /// </summary>
    private async Task<HttpResponseMessage> RunWhilePaymentInFlightAsync(string studentId, string chargeId, decimal amount, Func<Task<HttpResponseMessage>> whileInFlight)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SchoolFeeContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock({0})", PaymentLockKey);

        var student = await db.Students.SingleAsync(s => s.Id == studentId);
        var payment = new Payment
        {
            SchoolId = student.SchoolId,
            StudentId = student.Id,
            StudentName = student.Name,
            AdmissionNo = student.AdmissionNo,
            ClassName = student.ClassName,
            ReceiptNo = $"TEST-{Guid.NewGuid():N}",
            PaymentDate = SchoolFeeBackend.Application.Services.SchoolClock.System.Today,
            AmountReceived = amount,
            Mode = "Cash",
            ReceivedBy = "in-flight payment",
            Status = "Active",
        };
        payment.Allocations.Add(new PaymentAllocation { PaymentId = payment.Id, StudentChargeId = chargeId, ChargeTypeName = "Books", AmountApplied = amount });
        db.Payments.Add(payment);
        await db.SaveChangesAsync();

        var request = whileInFlight();
        var finishedBeforePaymentCommitted = await Task.WhenAny(request, Task.Delay(1500)) == request;
        await transaction.CommitAsync();
        var response = await request;

        Assert.False(finishedBeforePaymentCommitted, $"the charge change completed ({response.StatusCode}) while a payment allocating to the charge was still in flight");
        return response;
    }

    [Fact]
    public async Task Charge_cannot_be_reduced_below_a_payment_that_was_in_flight()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        var chargeId = (await AddChargeAsync(_factory.Admin, studentId, 1000, "2000-01-01")).GetProperty("id").GetString()!;

        var response = await RunWhilePaymentInFlightAsync(studentId, chargeId, 1000, () =>
            _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}/charges/{chargeId}", new { amount = 200, dueDate = "2000-01-01" }));

        await AssertStatusAsync(response, HttpStatusCode.BadRequest);
        var amount = await _factory.WithDbAsync(db => db.StudentCharges.Where(c => c.Id == chargeId).Select(c => c.Amount).SingleAsync());
        Assert.Equal(1000m, amount);
    }

    [Fact]
    public async Task Charge_cannot_be_deleted_while_a_payment_allocating_to_it_is_in_flight()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        var chargeId = (await AddChargeAsync(_factory.Admin, studentId, 700, "2000-01-01")).GetProperty("id").GetString()!;

        var response = await RunWhilePaymentInFlightAsync(studentId, chargeId, 700, () =>
            _factory.Admin.DeleteAsync($"/api/students/{studentId}/charges/{chargeId}"));

        await AssertStatusAsync(response, HttpStatusCode.BadRequest);
        Assert.True(await _factory.WithDbAsync(db => db.StudentCharges.AnyAsync(c => c.Id == chargeId)));
    }

    [Fact]
    public async Task Charge_add_edit_and_delete_are_audited_with_the_signed_in_user()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        var chargeId = (await AddChargeAsync(_factory.Admin, studentId, 1500, "2026-05-01")).GetProperty("id").GetString()!;

        await AssertStatusAsync(await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}/charges/{chargeId}", new { amount = 500, dueDate = "2026-06-01" }), HttpStatusCode.OK);
        await AssertStatusAsync(await _factory.Admin.DeleteAsync($"/api/students/{studentId}/charges/{chargeId}"), HttpStatusCode.NoContent);

        var audit = await _factory.WithDbAsync(db => db.AuditLogEntries
            .Where(e => e.TableName == "student_charges" && e.RecordId == chargeId)
            .ToListAsync());

        Assert.All(audit, e => Assert.Equal(ApiFactory.AdminUser, e.ChangedBy));
        Assert.Contains(audit, e => e.Field == "amount" && e.OldValue == null && e.Reason == "Manual student charge added");
        Assert.Contains(audit, e => e.Field == "amount" && e.OldValue == "1500.00" && e.NewValue == "500.00");
        Assert.Contains(audit, e => e.Field == "due_date" && e.OldValue == "2026-05-01" && e.NewValue == "2026-06-01");
        Assert.Contains(audit, e => e.Field == "amount" && e.OldValue == "500.00" && e.NewValue == null && e.Reason!.StartsWith("Student charge deleted"));
    }
}
