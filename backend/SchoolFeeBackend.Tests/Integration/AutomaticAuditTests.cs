using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Entities;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Infrastructure.AuthTestHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>
/// The automatic audit trail (AuditSaveChangesInterceptor): every create/update/delete of an audited entity (students,
/// student charges, payments, users) produces exactly one entry per change in the format the audit log page and the
/// student History tab read; generated/side-effect rows are covered by their owner's entry; secrets are never logged;
/// and audit rows commit or roll back with the change they describe.
/// </summary>
[Collection(ApiCollection.Name)]
public class AutomaticAuditTests
{
    private readonly ApiFactory _factory;

    public AutomaticAuditTests(ApiFactory factory) => _factory = factory;

    private Task<List<AuditLogEntry>> AuditAsync(string table, string recordId)
        => _factory.WithDbAsync(db => db.AuditLogEntries.AsNoTracking()
            .Where(a => a.TableName == table && a.RecordId == recordId)
            .OrderBy(a => a.ChangedAt).ThenBy(a => a.Field)
            .ToListAsync());

    private static void AssertTimestamp(AuditLogEntry entry)
    {
        var parsed = DateTimeOffset.Parse(entry.ChangedAt, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(TimeSpan.Zero, parsed.Offset); // UTC ISO-8601, as before (the UI shows it in IST)
        Assert.True(Math.Abs((DateTimeOffset.UtcNow - parsed).TotalMinutes) < 10);
    }

    // ---------------------------------------------------------------- students

    [Fact]
    public async Task Student_create_update_and_delete_each_write_exactly_one_entry()
    {
        var (studentId, admissionNo) = await CreateTestStudentAsync(_factory.Admin);

        var created = Assert.Single(await AuditAsync("students", studentId));
        Assert.Equal(("student", null, ApiFactory.AdminUser, ApiFactory.SeedSchoolId), (created.Field, created.OldValue, created.ChangedBy, created.SchoolId));
        Assert.Equal($"#{admissionNo} Test Student {admissionNo} (Nursery)", created.NewValue);
        Assert.Matches(@"^Student created \(\d+ charges generated\)$", created.Reason);
        AssertTimestamp(created);

        // The generated charges are covered by the student's entry, not logged one by one.
        var chargeIds = await _factory.WithDbAsync(db => db.StudentCharges.Where(c => c.StudentId == studentId).Select(c => c.Id).ToListAsync());
        Assert.NotEmpty(chargeIds);
        Assert.Contains($"({chargeIds.Count} charges generated)", created.Reason);
        Assert.False(await _factory.WithDbAsync(db => db.AuditLogEntries.AnyAsync(a => chargeIds.Contains(a.RecordId))));

        var update = await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}", TestStudentBody(admissionNo, "cls-nur", contactNo: "9000000001"));
        await AssertStatusAsync(update, HttpStatusCode.OK);
        var afterUpdate = await AuditAsync("students", studentId);
        Assert.Equal(2, afterUpdate.Count);
        var changed = afterUpdate.Single(a => a.Reason == "Student updated");
        Assert.Equal(("contact_no", null, "9000000001", ApiFactory.AdminUser), (changed.Field, changed.OldValue, changed.NewValue, changed.ChangedBy));

        await AssertStatusAsync(await _factory.Admin.DeleteAsync($"/api/students/{studentId}"), HttpStatusCode.OK);
        var afterDelete = await AuditAsync("students", studentId);
        Assert.Equal(3, afterDelete.Count);
        var deleted = afterDelete.Single(a => a.Reason!.StartsWith("Student deleted"));
        Assert.Equal(("student", $"#{admissionNo} Test Student {admissionNo} (Nursery)", null), (deleted.Field, deleted.OldValue, deleted.NewValue));
        Assert.Equal($"Student deleted ({chargeIds.Count} charges removed)", deleted.Reason);
        Assert.False(await _factory.WithDbAsync(db => db.AuditLogEntries.AnyAsync(a => chargeIds.Contains(a.RecordId))));
    }

    [Fact]
    public async Task Student_History_tab_query_returns_the_automatic_entries()
    {
        var (studentId, admissionNo) = await CreateTestStudentAsync(_factory.Admin);
        await AssertStatusAsync(await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}", TestStudentBody(admissionNo, "cls-nur", name: "History Renamed")), HttpStatusCode.OK);

        var page = await ReadJsonAsync(await _factory.Admin.GetAsync($"/api/audit-log?table=students&recordId={studentId}&page=1&pageSize=20"));
        Assert.Equal(2, page.GetProperty("total").GetInt32());
        var fields = page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("field").GetString()).ToList();
        Assert.Equal(new[] { "name", "student" }, fields); // newest first
    }

    // ---------------------------------------------------------------- student charges

    [Fact]
    public async Task Charge_create_update_and_delete_each_write_exactly_one_entry()
    {
        var (studentId, _) = await CreateTestStudentAsync(_factory.Admin);
        var charge = await AddChargeAsync(_factory.Admin, studentId, 1234.5m, "2026-05-01");
        var chargeId = charge.GetProperty("id").GetString()!;

        var created = Assert.Single(await AuditAsync("student_charges", chargeId));
        Assert.Equal(("amount", null, "1234.50", "Manual student charge added"), (created.Field, created.OldValue, created.NewValue, created.Reason));
        Assert.Equal((ApiFactory.AdminUser, ApiFactory.SeedSchoolId), (created.ChangedBy, created.SchoolId));

        var update = await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}/charges/{chargeId}", new { amount = 1000, dueDate = "2026-05-01" });
        await AssertStatusAsync(update, HttpStatusCode.OK);
        var afterUpdate = await AuditAsync("student_charges", chargeId);
        Assert.Equal(2, afterUpdate.Count);
        var amount = afterUpdate.Single(a => a.Reason == "Student charge updated");
        Assert.Equal(("amount", "1234.50", "1000.00"), (amount.Field, amount.OldValue, amount.NewValue));

        // An edit that changes nothing writes nothing (1000 == 1000.00).
        await AssertStatusAsync(await _factory.Admin.PutAsJsonAsync($"/api/students/{studentId}/charges/{chargeId}", new { amount = 1000.00, dueDate = "2026-05-01" }), HttpStatusCode.OK);
        Assert.Equal(2, (await AuditAsync("student_charges", chargeId)).Count);

        await AssertStatusAsync(await _factory.Admin.DeleteAsync($"/api/students/{studentId}/charges/{chargeId}"), HttpStatusCode.NoContent);
        var afterDelete = await AuditAsync("student_charges", chargeId);
        Assert.Equal(3, afterDelete.Count);
        var deleted = afterDelete.Single(a => a.Reason!.StartsWith("Student charge deleted"));
        Assert.Equal(("amount", "1000.00", null, "Student charge deleted (Books, due 2026-05-01)"), (deleted.Field, deleted.OldValue, deleted.NewValue, deleted.Reason));
    }

    // ---------------------------------------------------------------- payments

    [Fact]
    public async Task Payment_create_and_void_each_write_exactly_one_entry()
    {
        var (studentId, _) = await CreateTestStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 800, Today());
        var payment = await CreatePaymentAsync(_factory.Admin, studentId, 250.5m);
        var paymentId = payment.GetProperty("id").GetString()!;

        var created = Assert.Single(await AuditAsync("payments", paymentId));
        Assert.Equal(("amount_received", null, "250.50", "Fee collection entry"), (created.Field, created.OldValue, created.NewValue, created.Reason));
        // The signed-in user, never the client-supplied receivedBy.
        Assert.Equal((ApiFactory.AdminUser, ApiFactory.SeedSchoolId), (created.ChangedBy, created.SchoolId));

        // Allocations are part of the payment: no entries of their own, and the charges they paid are unchanged rows.
        var allocationIds = await _factory.WithDbAsync(db => db.PaymentAllocations.Where(a => a.PaymentId == paymentId).Select(a => a.Id).ToListAsync());
        Assert.NotEmpty(allocationIds);
        Assert.False(await _factory.WithDbAsync(db => db.AuditLogEntries.AnyAsync(a => allocationIds.Contains(a.RecordId))));

        var voided = await _factory.Admin.PostAsJsonAsync($"/api/payments/{paymentId}/void", new { reason = "Wrong student selected", changedBy = "spoofed" });
        await AssertStatusAsync(voided, HttpStatusCode.NoContent);
        var afterVoid = await AuditAsync("payments", paymentId);
        Assert.Equal(2, afterVoid.Count);
        var voidEntry = afterVoid.Single(a => a.Field == "status");
        Assert.Equal(("Active", "Voided", "Wrong student selected", ApiFactory.AdminUser), (voidEntry.OldValue, voidEntry.NewValue, voidEntry.Reason, voidEntry.ChangedBy));
    }

    // ---------------------------------------------------------------- users

    [Fact]
    public async Task User_create_update_activation_password_reset_and_delete_each_write_exactly_one_entry()
    {
        var user = await CreateUserAsync(_factory.SuperAdmin, "Staff", ApiFactory.SeedSchoolId);
        var created = Assert.Single(await AuditAsync("AppUser", user.Id));
        Assert.Equal(("Created", null, user.Username, "User created", ApiFactory.SuperAdminUser, ApiFactory.SeedSchoolId),
            (created.Field, created.OldValue, created.NewValue, created.Reason, created.ChangedBy, created.SchoolId));

        async Task<AuditLogEntry> NextAsync(int expectedTotal)
        {
            var all = await AuditAsync("AppUser", user.Id);
            Assert.Equal(expectedTotal, all.Count);
            return all.OrderBy(a => a.ChangedAt).Last();
        }

        await AssertStatusAsync(await _factory.SuperAdmin.PutAsJsonAsync($"/api/users/{user.Id}", new { role = "Admin", schoolId = ApiFactory.SeedSchoolId }), HttpStatusCode.OK);
        var role = await NextAsync(2);
        Assert.Equal(("Role", "Staff", "Admin", "User role changed"), (role.Field, role.OldValue, role.NewValue, role.Reason));

        await AssertStatusAsync(await _factory.SuperAdmin.PutAsJsonAsync($"/api/users/{user.Id}", new { role = "Admin", schoolId = ApiFactory.SeedSchoolId, remarks = "Front desk" }), HttpStatusCode.OK);
        var remarks = await NextAsync(3);
        Assert.Equal(("Remarks", null, "Front desk", "User remarks changed"), (remarks.Field, remarks.OldValue, remarks.NewValue, remarks.Reason));

        await AssertStatusAsync(await _factory.SuperAdmin.PostAsJsonAsync($"/api/users/{user.Id}/active", new { active = false }), HttpStatusCode.NoContent);
        var active = await NextAsync(4);
        Assert.Equal(("Active", "True", "False", "User activation changed"), (active.Field, active.OldValue, active.NewValue, active.Reason));

        await AssertStatusAsync(await _factory.SuperAdmin.PostAsJsonAsync($"/api/users/{user.Id}/reset-password", new { newPassword = "Reset#Pass9" }), HttpStatusCode.NoContent);
        var reset = await NextAsync(5);
        Assert.Equal(("Password", null, null, "Password reset by an administrator"), (reset.Field, reset.OldValue, reset.NewValue, reset.Reason));

        await AssertStatusAsync(await _factory.SuperAdmin.DeleteAsync($"/api/users/{user.Id}"), HttpStatusCode.NoContent);
        var deleted = await NextAsync(6);
        Assert.Equal(("Deleted", user.Username, null, "User deleted", ApiFactory.SeedSchoolId), (deleted.Field, deleted.OldValue, deleted.NewValue, deleted.Reason, deleted.SchoolId));
    }

    [Fact]
    public async Task Moving_a_user_between_schools_is_a_single_SuperAdmin_only_entry()
    {
        var otherSchool = await CreateSchoolAsync(_factory);
        var user = await CreateUserAsync(_factory.SuperAdmin, "Staff", ApiFactory.SeedSchoolId);
        await AssertStatusAsync(await _factory.SuperAdmin.PutAsJsonAsync($"/api/users/{user.Id}", new { role = "Staff", schoolId = otherSchool }), HttpStatusCode.OK);

        var move = Assert.Single((await AuditAsync("AppUser", user.Id)).Where(a => a.Field == "SchoolId"));
        Assert.Equal((ApiFactory.SeedSchoolId, otherSchool, string.Empty, "User school changed"), (move.OldValue, move.NewValue, move.SchoolId, move.Reason));
    }

    [Fact]
    public async Task Own_password_change_and_login_are_audited_without_secrets()
    {
        var user = await CreateUserAsync(_factory.Admin, "Staff");
        using var client = await _factory.LoginClientAsync(user.Username, user.Password);
        var changed = await client.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = user.Password, newPassword = "Changed#Pass7" });
        await AssertStatusAsync(changed, HttpStatusCode.NoContent);
        (await _factory.LoginClientAsync(user.Username, "Changed#Pass7")).Dispose();

        var entries = await AuditAsync("AppUser", user.Id);
        // Created, LoginSuccess, Password, LoginSuccess: logins update LastLogin but add no automatic entry of their own.
        Assert.Equal(new[] { "Created", "LoginSuccess", "LoginSuccess", "Password" }, entries.Select(e => e.Field).OrderBy(f => f, StringComparer.Ordinal));
        var password = entries.Single(e => e.Field == "Password");
        Assert.Equal((null, null, "Password changed by the user", user.Username), (password.OldValue, password.NewValue, password.Reason, password.ChangedBy));

        await AssertNoSecretsLoggedAsync(user.Password, "Changed#Pass7", "Reset#Pass9");
    }

    /// <summary>No audit value anywhere is a password, a password hash or a security stamp of any account.</summary>
    private async Task AssertNoSecretsLoggedAsync(params string[] plaintextPasswords)
    {
        var secrets = await _factory.WithDbAsync(db => db.AppUsers.IgnoreQueryFilters()
            .Select(u => new { u.Password, u.SecurityStamp }).ToListAsync());
        var forbidden = secrets.SelectMany(s => new[] { s.Password, s.SecurityStamp }).Concat(plaintextPasswords)
            .Where(v => !string.IsNullOrEmpty(v)).ToHashSet(StringComparer.Ordinal);
        var values = await _factory.WithDbAsync(db => db.AuditLogEntries
            .Select(a => new { a.OldValue, a.NewValue, a.Reason, a.Field }).ToListAsync());
        foreach (var value in values.SelectMany(v => new[] { v.OldValue, v.NewValue, v.Reason, v.Field }).Where(v => v is not null))
        {
            Assert.DoesNotContain(value!, forbidden);
            Assert.False(value!.StartsWith("$2", StringComparison.Ordinal), $"BCrypt hash in the audit log: {value[..3]}...");
            Assert.DoesNotContain(forbidden, secret => secret.Length >= 8 && value!.Contains(secret, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task No_audit_entry_ever_holds_a_password_hash_or_security_stamp()
    {
        // Exercise every user path once more, then scan the whole log.
        var user = await CreateUserAsync(_factory.SuperAdmin, "Staff", ApiFactory.SeedSchoolId);
        await AssertStatusAsync(await _factory.SuperAdmin.PostAsJsonAsync($"/api/users/{user.Id}/reset-password", new { newPassword = "Reset#Pass9" }), HttpStatusCode.NoContent);
        await AssertStatusAsync(await _factory.SuperAdmin.PostAsJsonAsync($"/api/users/{user.Id}/active", new { active = false }), HttpStatusCode.NoContent);
        await AssertNoSecretsLoggedAsync(user.Password, "Reset#Pass9");
    }

    // ---------------------------------------------------------------- transactions

    private IServiceScope ActingScope(string username)
    {
        var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<HttpTenantContext>().UseFixed(new FixedTenantContext(true, null, "u-" + username, username));
        return scope;
    }

    [Fact]
    public async Task A_rolled_back_transaction_leaves_no_audit_entry()
    {
        var (studentId, _) = await CreateTestStudentAsync(_factory.Admin);
        var actor = $"rollback.{Guid.NewGuid():N}"[..20];

        using (var scope = ActingScope(actor))
        {
            var db = scope.ServiceProvider.GetRequiredService<SchoolFeeContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            var student = await db.Students.SingleAsync(s => s.Id == studentId);
            student.Remarks = "Never committed";
            await db.SaveChangesAsync();

            // Inside the transaction the audit row exists, written by the same SaveChanges...
            Assert.True(await db.AuditLogEntries.AnyAsync(a => a.RecordId == studentId && a.ChangedBy == actor && a.Field == "remarks"));
            await transaction.RollbackAsync();
        }

        // ...and it is gone with the change.
        Assert.Null(await _factory.WithDbAsync(db => db.Students.Where(s => s.Id == studentId).Select(s => s.Remarks).SingleAsync()));
        Assert.False(await _factory.WithDbAsync(db => db.AuditLogEntries.AnyAsync(a => a.ChangedBy == actor)));
    }

    [Fact]
    public async Task A_failed_save_writes_no_audit_entry_and_a_retry_writes_it_once()
    {
        var (studentId, _) = await CreateTestStudentAsync(_factory.Admin);
        var (_, takenAdmissionNo) = await CreateTestStudentAsync(_factory.Admin);
        var actor = $"retry.{Guid.NewGuid():N}"[..20];

        using var scope = ActingScope(actor);
        var db = scope.ServiceProvider.GetRequiredService<SchoolFeeContext>();
        var student = await db.Students.SingleAsync(s => s.Id == studentId);
        student.AdmissionNo = takenAdmissionNo; // violates the (SchoolId, AdmissionNo) unique index
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.False(await _factory.WithDbAsync(d => d.AuditLogEntries.AnyAsync(a => a.ChangedBy == actor)));
        Assert.Empty(db.ChangeTracker.Entries<AuditLogEntry>().Where(e => e.State == EntityState.Added));

        var freeAdmissionNo = NextAdmissionNo();
        student.AdmissionNo = freeAdmissionNo;
        await db.SaveChangesAsync();
        var entry = Assert.Single(await _factory.WithDbAsync(d => d.AuditLogEntries.Where(a => a.ChangedBy == actor).ToListAsync()));
        Assert.Equal(("admission_no", freeAdmissionNo.ToString(), "Student updated"), (entry.Field, entry.NewValue, entry.Reason));
    }

    [Fact]
    public async Task Payment_audit_commits_inside_the_ledger_locked_transaction()
    {
        // The payment and its audit row are written by one SaveChanges inside the payment's transaction (which holds
        // the ledger advisory lock); both are visible together afterwards, and a payment rejected inside that
        // transaction leaves no audit row.
        var (studentId, _) = await CreateTestStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 100, Today());
        var before = await _factory.WithDbAsync(db => db.AuditLogEntries.CountAsync(a => a.TableName == "payments"));

        var tooMuch = await PostPaymentAsync(_factory.Admin, studentId, 1_000_000);
        Assert.Equal(HttpStatusCode.BadRequest, tooMuch.StatusCode);
        Assert.Equal(before, await _factory.WithDbAsync(db => db.AuditLogEntries.CountAsync(a => a.TableName == "payments")));

        var payment = await CreatePaymentAsync(_factory.Admin, studentId, 100);
        var paymentId = payment.GetProperty("id").GetString()!;
        Assert.Single(await AuditAsync("payments", paymentId));
        Assert.Equal(before + 1, await _factory.WithDbAsync(db => db.AuditLogEntries.CountAsync(a => a.TableName == "payments")));
    }

    [Fact]
    public async Task Reference_data_and_noise_tables_are_not_audited()
    {
        var user = await CreateUserAsync(_factory.Admin, "Staff");
        var before = await _factory.WithDbAsync(db => db.AuditLogEntries.CountAsync());
        var classId = await CreateClassAsync(_factory);
        await CreateFeeStructureAsync(_factory.Admin, classId, 300);
        // Logout writes a revoked token: never audited.
        using (var client = await _factory.LoginClientAsync(user.Username, user.Password))
        {
            await AssertStatusAsync(await client.PostAsync("/api/auth/logout", null), HttpStatusCode.OK);
        }

        // Only the login itself is new (a business event written by hand), nothing for the class/fee/token rows.
        var added = await _factory.WithDbAsync(db => db.AuditLogEntries.OrderByDescending(a => a.ChangedAt).Take(1).ToListAsync());
        Assert.Equal(1, await _factory.WithDbAsync(db => db.AuditLogEntries.CountAsync()) - before);
        Assert.Equal("LoginSuccess", added.First().Field);
    }
}
