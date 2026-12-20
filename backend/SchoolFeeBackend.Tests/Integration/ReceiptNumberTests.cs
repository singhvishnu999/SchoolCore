using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>Each school numbers its own receipts "{ReceiptPrefix}-{number:D5}" from its own counter.</summary>
[Collection(ApiCollection.Name)]
public class ReceiptNumberTests
{
    private readonly ApiFactory _factory;

    public ReceiptNumberTests(ApiFactory factory) => _factory = factory;

    private static object SchoolBody(string name, string? receiptPrefix = null, string status = "Active") => new
    {
        name,
        academicYearStartMonth = 4,
        currentAcademicYear = "2026-27",
        status,
        receiptPrefix,
    };

    private async Task<JsonElement> CreateSchoolAsync(string name, string? receiptPrefix = null)
    {
        var response = await _factory.SuperAdmin.PostAsJsonAsync("/api/schools", SchoolBody(name, receiptPrefix));
        await AssertStatusAsync(response, HttpStatusCode.Created);
        return await ReadJsonAsync(response);
    }

    /// <summary>A new school with its own prefix and a student owing 10,000 there.</summary>
    private async Task<(string SchoolId, string Prefix, string StudentId)> SchoolWithDebtorAsync()
    {
        var school = await CreateSchoolAsync($"Receipt School {Guid.NewGuid():N}"[..28], UniqueReceiptPrefix());
        var schoolId = school.GetProperty("id").GetString()!;
        var classId = await CreateClassAsync(_factory, schoolId);
        var (studentId, _) = await CreateTestStudentAsync(_factory.SuperAdmin, classId, schoolId: schoolId);
        await AddChargeAsync(_factory.SuperAdmin, studentId, 10_000, "2020-01-01");
        return (schoolId, school.GetProperty("receiptPrefix").GetString()!, studentId);
    }

    private async Task<string> PayAsync(string studentId, decimal amount = 10)
        => (await CreatePaymentAsync(_factory.SuperAdmin, studentId, amount)).GetProperty("receiptNo").GetString()!;

    [Fact]
    public async Task Each_school_numbers_its_receipts_from_00001_with_its_own_prefix()
    {
        var (_, prefixA, studentA) = await SchoolWithDebtorAsync();
        var (_, prefixB, studentB) = await SchoolWithDebtorAsync();

        Assert.Equal($"{prefixA}-00001", await PayAsync(studentA));
        Assert.Equal($"{prefixB}-00001", await PayAsync(studentB));
        Assert.Equal($"{prefixA}-00002", await PayAsync(studentA));
        Assert.Equal($"{prefixA}-00003", await PayAsync(studentA));
        Assert.Equal($"{prefixB}-00002", await PayAsync(studentB));
    }

    [Fact]
    public async Task Seeded_school_continues_its_RPS_sequence()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 1000, "2020-01-01");

        var receipt = (await CreatePaymentAsync(_factory.Admin, studentId, 10)).GetProperty("receiptNo").GetString()!;

        Assert.Matches(@"^RPS-\d{5}$", receipt);
        var counter = await _factory.WithDbAsync(db => db.ReceiptCounters.Where(c => c.SchoolId == ApiFactory.SeedSchoolId).Select(c => c.LastNumber).SingleAsync());
        Assert.Equal($"RPS-{counter:D5}", receipt);
        var seededReceipts = await _factory.WithDbAsync(db => db.Payments.CountAsync(p => p.SchoolId == ApiFactory.SeedSchoolId && p.ReceivedBy == "staff.meena" && p.Remarks == null));
        Assert.True(counter > seededReceipts, "new receipts continue after the seeded ones");
    }

    [Fact]
    public async Task Concurrent_payments_in_one_school_get_unique_consecutive_numbers()
    {
        var (schoolId, prefix, studentId) = await SchoolWithDebtorAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => PostPaymentAsync(_factory.SuperAdmin, studentId, 5)));
        foreach (var response in responses)
        {
            await AssertStatusAsync(response, HttpStatusCode.Created);
        }

        var receipts = await _factory.WithDbAsync(db => db.Payments.Where(p => p.SchoolId == schoolId).Select(p => p.ReceiptNo).ToListAsync());
        Assert.Equal(Enumerable.Range(1, 12).Select(n => $"{prefix}-{n:D5}"), receipts.OrderBy(r => r, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Concurrent_payments_in_different_schools_are_independent()
    {
        var (_, prefixA, studentA) = await SchoolWithDebtorAsync();
        var (_, prefixB, studentB) = await SchoolWithDebtorAsync();

        var receipts = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => PayAsync(i % 2 == 0 ? studentA : studentB)));

        Assert.Equal(Enumerable.Range(1, 5).Select(n => $"{prefixA}-{n:D5}"), receipts.Where(r => r.StartsWith(prefixA + "-")).OrderBy(r => r, StringComparer.Ordinal));
        Assert.Equal(Enumerable.Range(1, 5).Select(n => $"{prefixB}-{n:D5}"), receipts.Where(r => r.StartsWith(prefixB + "-")).OrderBy(r => r, StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_rejected_payment_does_not_use_up_a_receipt_number()
    {
        var (_, prefix, studentId) = await SchoolWithDebtorAsync();
        Assert.Equal($"{prefix}-00001", await PayAsync(studentId));

        await AssertStatusAsync(await PostPaymentAsync(_factory.SuperAdmin, studentId, 1_000_000), HttpStatusCode.BadRequest);

        Assert.Equal($"{prefix}-00002", await PayAsync(studentId));
    }

    [Fact]
    public async Task Receipt_numbers_are_unique_per_school_in_the_database()
    {
        var (schoolId, prefix, studentId) = await SchoolWithDebtorAsync();
        var receipt = await PayAsync(studentId);
        Assert.Equal($"{prefix}-00001", receipt);

        // Even if the counter were wound back by hand, the unique index refuses a second copy of a receipt number.
        await _factory.WithDbAsync(db => db.Database.ExecuteSqlAsync($"UPDATE \"ReceiptCounters\" SET \"LastNumber\" = 0 WHERE \"SchoolId\" = {schoolId}"));
        var duplicate = await PostPaymentAsync(_factory.SuperAdmin, studentId, 10);
        Assert.NotEqual(HttpStatusCode.Created, duplicate.StatusCode);
        Assert.Equal(1, await _factory.WithDbAsync(db => db.Payments.CountAsync(p => p.SchoolId == schoolId)));
        await _factory.WithDbAsync(db => db.Database.ExecuteSqlAsync($"UPDATE \"ReceiptCounters\" SET \"LastNumber\" = 1 WHERE \"SchoolId\" = {schoolId}"));
    }

    [Theory]
    [InlineData("Green Valley Higher Secondary School", "GVHS")] // at most 4 initials
    [InlineData("St. Xavier's School", "SXS")]
    [InlineData("  sunrise   academy ", "SA")]
    [InlineData("Kendriyavidyalaya", "KEN")]                     // one word: its first 3 letters
    [InlineData("123 456", "SCH")]                               // no letters
    public void Default_prefix_is_the_initials_of_the_name(string name, string expected)
        => Assert.Equal(expected, ReceiptPrefixes.DefaultFor(name));

    [Fact]
    public void Default_prefix_collisions_get_a_digit_appended()
    {
        Assert.Equal("ABCD", ReceiptPrefixes.FirstFree("ABCD", new HashSet<string> { "XY" }));
        Assert.Equal("ABCD2", ReceiptPrefixes.FirstFree("ABCD", new HashSet<string> { "ABCD" }));
        Assert.Equal("ABCD3", ReceiptPrefixes.FirstFree("ABCD", new HashSet<string> { "ABCD", "ABCD2" }));
        var taken = new HashSet<string> { "ABCD" };
        for (var n = 2; n <= 9; n++) taken.Add($"ABCD{n}");
        Assert.Equal("ABCD10", ReceiptPrefixes.FirstFree("ABCD", taken));
        for (var n = 10; n <= 99; n++) taken.Add($"ABCD{n}");
        Assert.Equal("ABC100", ReceiptPrefixes.FirstFree("ABCD", taken)); // cut to fit 6 characters
    }

    [Fact]
    public async Task New_school_gets_a_default_prefix_and_a_taken_one_gets_a_digit()
    {
        var name = $"Quiet Zebra {Guid.NewGuid():N}"[..20];
        var expected = ReceiptPrefixes.DefaultFor(name);
        var taken = (await _factory.WithDbAsync(db => db.Schools.Select(s => s.ReceiptPrefix).ToListAsync())).ToHashSet();

        var first = await CreateSchoolAsync(name);
        Assert.Equal(ReceiptPrefixes.FirstFree(expected, taken), first.GetProperty("receiptPrefix").GetString());
        taken.Add(first.GetProperty("receiptPrefix").GetString()!);

        var second = await CreateSchoolAsync(name);
        Assert.Equal(ReceiptPrefixes.FirstFree(expected, taken), second.GetProperty("receiptPrefix").GetString());
        Assert.NotEqual(first.GetProperty("receiptPrefix").GetString(), second.GetProperty("receiptPrefix").GetString());

        var listed = await ReadJsonAsync(await _factory.SuperAdmin.GetAsync($"/api/schools/{first.GetProperty("id").GetString()}"));
        Assert.Equal(first.GetProperty("receiptPrefix").GetString(), listed.GetProperty("receiptPrefix").GetString());
    }

    [Fact]
    public async Task SuperAdmin_sets_an_explicit_prefix_which_is_normalized_to_upper_case()
    {
        var prefix = UniqueReceiptPrefix();
        var school = await CreateSchoolAsync($"Explicit {Guid.NewGuid():N}"[..20], $" {prefix.ToLowerInvariant()} ");
        Assert.Equal(prefix, school.GetProperty("receiptPrefix").GetString());
    }

    [Theory]
    [InlineData("A")]
    [InlineData("ABCDEFG")]
    [InlineData("AB-C")]
    [InlineData("AB C")]
    [InlineData("ÄBC")]
    public async Task Malformed_prefix_is_a_400(string prefix)
    {
        var create = await _factory.SuperAdmin.PostAsJsonAsync("/api/schools", SchoolBody($"Bad Prefix {Guid.NewGuid():N}"[..20], prefix));
        await AssertStatusAsync(create, HttpStatusCode.BadRequest);
        Assert.Contains("ReceiptPrefix", await create.Content.ReadAsStringAsync());

        var school = await CreateSchoolAsync($"Bad Prefix {Guid.NewGuid():N}"[..20], UniqueReceiptPrefix());
        var id = school.GetProperty("id").GetString()!;
        var update = await _factory.SuperAdmin.PutAsJsonAsync($"/api/schools/{id}", SchoolBody(school.GetProperty("name").GetString()!, prefix));
        await AssertStatusAsync(update, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Prefix_of_another_school_is_a_409()
    {
        var existing = await CreateSchoolAsync($"Owner {Guid.NewGuid():N}"[..20], UniqueReceiptPrefix());
        var taken = existing.GetProperty("receiptPrefix").GetString()!;

        var create = await _factory.SuperAdmin.PostAsJsonAsync("/api/schools", SchoolBody($"Copycat {Guid.NewGuid():N}"[..20], taken));
        await AssertStatusAsync(create, HttpStatusCode.Conflict);

        var other = await CreateSchoolAsync($"Other {Guid.NewGuid():N}"[..20], UniqueReceiptPrefix());
        var update = await _factory.SuperAdmin.PutAsJsonAsync($"/api/schools/{other.GetProperty("id").GetString()}", SchoolBody(other.GetProperty("name").GetString()!, taken.ToLowerInvariant()));
        await AssertStatusAsync(update, HttpStatusCode.Conflict);
        Assert.Contains("already used", await update.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SuperAdmin_can_change_the_prefix_and_numbering_continues()
    {
        var (schoolId, prefix, studentId) = await SchoolWithDebtorAsync();
        Assert.Equal($"{prefix}-00001", await PayAsync(studentId));

        var school = await ReadJsonAsync(await _factory.SuperAdmin.GetAsync($"/api/schools/{schoolId}"));
        var newPrefix = UniqueReceiptPrefix();
        var update = await _factory.SuperAdmin.PutAsJsonAsync($"/api/schools/{schoolId}", SchoolBody(school.GetProperty("name").GetString()!, newPrefix));
        await AssertStatusAsync(update, HttpStatusCode.OK);
        Assert.Equal(newPrefix, (await ReadJsonAsync(update)).GetProperty("receiptPrefix").GetString());

        Assert.Equal($"{newPrefix}-00002", await PayAsync(studentId));

        // Omitting the prefix keeps it.
        var keep = await _factory.SuperAdmin.PutAsJsonAsync($"/api/schools/{schoolId}", SchoolBody(school.GetProperty("name").GetString()!));
        await AssertStatusAsync(keep, HttpStatusCode.OK);
        Assert.Equal(newPrefix, (await ReadJsonAsync(keep)).GetProperty("receiptPrefix").GetString());
    }

    [Fact]
    public async Task Admin_cannot_change_the_prefix_of_their_school()
    {
        var current = await ReadJsonAsync(await _factory.Admin.GetAsync($"/api/schools/{ApiFactory.SeedSchoolId}"));
        object Body(string? receiptPrefix) => new
        {
            name = current.GetProperty("name").GetString(),
            academicYearStartMonth = current.GetProperty("academicYearStartMonth").GetInt32(),
            currentAcademicYear = current.GetProperty("currentAcademicYear").GetString(),
            status = current.GetProperty("status").GetString(),
            receiptPrefix,
        };

        var change = await _factory.Admin.PutAsJsonAsync($"/api/schools/{ApiFactory.SeedSchoolId}", Body("ZZ9"));
        await AssertStatusAsync(change, HttpStatusCode.Forbidden);

        // Resending the current prefix (in any case) or leaving it out is fine.
        await AssertStatusAsync(await _factory.Admin.PutAsJsonAsync($"/api/schools/{ApiFactory.SeedSchoolId}", Body("rps")), HttpStatusCode.OK);
        await AssertStatusAsync(await _factory.Admin.PutAsJsonAsync($"/api/schools/{ApiFactory.SeedSchoolId}", Body(null)), HttpStatusCode.OK);
        Assert.Equal("RPS", await _factory.WithDbAsync(db => db.Schools.Where(s => s.Id == ApiFactory.SeedSchoolId).Select(s => s.ReceiptPrefix).SingleAsync()));
    }

    [Fact]
    public async Task Deleting_a_school_without_payments_removes_its_counter()
    {
        var school = await CreateSchoolAsync($"Short Lived {Guid.NewGuid():N}"[..24], UniqueReceiptPrefix());
        var id = school.GetProperty("id").GetString()!;
        await _factory.WithDbAsync(db => db.Database.ExecuteSqlAsync($"INSERT INTO \"ReceiptCounters\" (\"SchoolId\", \"LastNumber\") VALUES ({id}, 0)"));

        await AssertStatusAsync(await _factory.SuperAdmin.DeleteAsync($"/api/schools/{id}"), HttpStatusCode.OK);
        Assert.False(await _factory.WithDbAsync(db => db.ReceiptCounters.AnyAsync(c => c.SchoolId == id)));
    }
}
