using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>
/// GET /api/reports/*: the numbers of every report (voided receipts excluded, IST day boundaries, as-of dates), role access
/// and school isolation. Numeric tests run in a fresh school (queried by the SuperAdmin with ?schoolId=) and in 2031, so
/// other tests' data in the seeded school cannot change the totals.
/// </summary>
[Collection(ApiCollection.Name)]
public class ReportTests
{
    private readonly ApiFactory _factory;

    public ReportTests(ApiFactory factory) => _factory = factory;

    private HttpClient Sa => _factory.SuperAdmin;

    // ------------------------------------------------------------------ helpers

    private async Task<(string SchoolId, string ClassId)> NewSchoolAsync()
    {
        var schoolId = await CreateSchoolAsync(_factory);
        var classId = await CreateClassAsync(_factory, schoolId);
        return (schoolId, classId);
    }

    private async Task<(string Id, int AdmissionNo)> NewStudentAsync(string schoolId, string classId, string? contactNo = null)
    {
        var admissionNo = NextAdmissionNo();
        var response = await Sa.PostAsJsonAsync("/api/students", TestStudentBody(admissionNo, classId, contactNo: contactNo, schoolId: schoolId));
        await AssertStatusAsync(response, HttpStatusCode.Created);
        return ((await ReadJsonAsync(response)).GetProperty("id").GetString()!, admissionNo);
    }

    private async Task ChargeAsync(string studentId, string chargeTypeId, string chargeTypeName, decimal amount, string dueDate)
    {
        var response = await Sa.PostAsJsonAsync($"/api/students/{studentId}/charges", new { chargeTypeId, chargeTypeName, description = chargeTypeName, amount, dueDate });
        await AssertStatusAsync(response, HttpStatusCode.Created);
    }

    private async Task<JsonElement> PayAsync(HttpClient client, string studentId, decimal amount, DateTimeOffset atUtc, string mode = "Cash", decimal concession = 0)
    {
        using (_factory.FreezeClock(atUtc))
        {
            var response = await client.PostAsJsonAsync("/api/payments", new { studentId, amountReceived = amount, concessionGiven = concession, mode, remarks = "report test", receivedBy = "x" });
            await AssertStatusAsync(response, HttpStatusCode.Created);
            return await ReadJsonAsync(response);
        }
    }

    private async Task VoidAsync(string paymentId)
        => await AssertStatusAsync(await Sa.PostAsJsonAsync($"/api/payments/{paymentId}/void", new { reason = "Entered by mistake", changedBy = "x" }), HttpStatusCode.NoContent);

    private static async Task<JsonElement> OkAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        await AssertStatusAsync(response, HttpStatusCode.OK);
        return await ReadJsonAsync(response);
    }

    private static decimal Dec(JsonElement element, string name) => element.GetProperty(name).GetDecimal();

    // ------------------------------------------------------------------ daily collection

    [Fact]
    public async Task Daily_collection_lists_receipts_and_totals_by_mode_and_collector_without_voided_ones()
    {
        var (schoolId, classId) = await NewSchoolAsync();
        var (studentId, admissionNo) = await NewStudentAsync(schoolId, classId);
        await ChargeAsync(studentId, "ct-books", "Books", 10_000, "2031-03-01");

        // 23:50 IST on the 10th is still the 10th; 00:10 IST on the 11th (18:40 UTC on the 10th) is already the 11th.
        await PayAsync(Sa, studentId, 100, Ist(2031, 3, 10, 23, 50));
        var cash = await PayAsync(Sa, studentId, 250.50m, Ist(2031, 3, 11, 0, 10), "Cash");
        await PayAsync(Sa, studentId, 400, Ist(2031, 3, 11, 10, 0), "UPI");
        await PayAsync(Sa, studentId, 50, Ist(2031, 3, 11, 11, 0), "cash ");
        var voided = await PayAsync(Sa, studentId, 999, Ist(2031, 3, 11, 12, 0), "UPI");
        await VoidAsync(voided.GetProperty("id").GetString()!);

        var report = await OkAsync(Sa, $"/api/reports/daily-collection?schoolId={schoolId}&from=2031-03-11&to=2031-03-11");

        Assert.Equal(schoolId, report.GetProperty("school").GetProperty("id").GetString());
        Assert.Equal("2031-03-11", report.GetProperty("from").GetString());
        var receipts = report.GetProperty("receipts").EnumerateArray().ToList();
        Assert.Equal(4, receipts.Count); // the voided receipt is listed, the 10th's is not
        Assert.All(receipts, r => Assert.Equal("2031-03-11", r.GetProperty("paymentDate").GetString()));
        Assert.Single(receipts, r => r.GetProperty("status").GetString() == "Voided");

        var first = receipts.Single(r => r.GetProperty("paymentId").GetString() == cash.GetProperty("id").GetString());
        Assert.Equal(admissionNo, first.GetProperty("admissionNo").GetInt32());
        Assert.Equal(250.50m, Dec(first, "amountReceived"));
        var collectedAt = DateTimeOffset.Parse(first.GetProperty("collectedAt").GetString()!);
        Assert.Equal(TimeSpan.FromHours(5.5), collectedAt.Offset);
        // Entry time comes from the audit trail, which records the real (not the frozen business) clock.
        Assert.InRange(collectedAt, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(1));

        Assert.Equal(3, report.GetProperty("receiptCount").GetInt32());
        Assert.Equal(700.50m, Dec(report, "totalCollected"));
        Assert.Equal(1, report.GetProperty("voidedCount").GetInt32());
        Assert.Equal(999m, Dec(report, "voidedAmount"));

        var byMode = report.GetProperty("byMode").EnumerateArray().ToDictionary(m => m.GetProperty("label").GetString()!.ToLowerInvariant(), m => (Count: m.GetProperty("receiptCount").GetInt32(), Amount: Dec(m, "amount")));
        Assert.Equal(2, byMode.Count); // "Cash" and "cash " are one mode
        Assert.Equal((2, 300.50m), byMode["cash"]);
        Assert.Equal((1, 400m), byMode["upi"]);

        var byCollector = report.GetProperty("byCollector").EnumerateArray().ToList();
        Assert.Equal(700.50m, byCollector.Sum(c => Dec(c, "amount")));
        Assert.Equal(ApiFactory.SuperAdminUser, Assert.Single(byCollector).GetProperty("label").GetString());

        var day = Assert.Single(report.GetProperty("byDay").EnumerateArray());
        Assert.Equal(700.50m, Dec(day, "amount"));

        var twoDays = await OkAsync(Sa, $"/api/reports/daily-collection?schoolId={schoolId}&from=2031-03-10&to=2031-03-11");
        Assert.Equal(800.50m, Dec(twoDays, "totalCollected"));
        Assert.Equal(new[] { 100m, 700.50m }, twoDays.GetProperty("byDay").EnumerateArray().Select(d => Dec(d, "amount")));
    }

    [Fact]
    public async Task Staff_sees_todays_collection_of_their_school_by_default()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        var payment = await CreatePaymentAsync(_factory.Staff, studentId, 123);

        var report = await OkAsync(_factory.Staff, "/api/reports/daily-collection");

        Assert.Equal(ApiFactory.SeedSchoolId, report.GetProperty("school").GetProperty("id").GetString());
        Assert.Equal(Today(), report.GetProperty("from").GetString());
        Assert.Equal(Today(), report.GetProperty("to").GetString());
        var receipt = Assert.Single(report.GetProperty("receipts").EnumerateArray(), r => r.GetProperty("paymentId").GetString() == payment.GetProperty("id").GetString());
        Assert.Equal(ApiFactory.StaffUser, receipt.GetProperty("receivedBy").GetString());
        Assert.NotEqual(JsonValueKind.Null, receipt.GetProperty("collectedAt").ValueKind);
    }

    // ------------------------------------------------------------------ collection summary + concessions

    private async Task<string> SummarySchoolAsync()
    {
        var (schoolId, classId) = await NewSchoolAsync();
        var (studentId, _) = await NewStudentAsync(schoolId, classId);
        await ChargeAsync(studentId, "ct-admission", "Admission Fee", 2000, "2031-04-01");
        await ChargeAsync(studentId, "ct-tuition", "Tuition", 1000, "2031-04-05");
        await ChargeAsync(studentId, "ct-transport", "Transport", 300, "2031-04-06");
        await ChargeAsync(studentId, "ct-books", "Books", 150, "2031-04-07");
        await ChargeAsync(studentId, "ct-tuition", "Tuition", 1000, "2031-05-05");

        // April: settles admission + tuition (3000) with 2800 cash and a 200 concession.
        await PayAsync(Sa, studentId, 2800, Ist(2031, 4, 10), concession: 200);
        // May: transport + books.
        await PayAsync(Sa, studentId, 450, Ist(2031, 5, 2), "UPI");
        // Voided, with a concession: counted nowhere.
        var voided = await PayAsync(Sa, studentId, 500, Ist(2031, 5, 3), concession: 50);
        await VoidAsync(voided.GetProperty("id").GetString()!);
        return schoolId;
    }

    [Fact]
    public async Task Collection_summary_splits_each_month_by_fee_head_and_reconciles_to_cash()
    {
        var schoolId = await SummarySchoolAsync();

        var report = await OkAsync(Sa, $"/api/reports/collection-summary?schoolId={schoolId}&from=2031-04-01&to=2031-06-30");

        var months = report.GetProperty("months").EnumerateArray().ToList();
        Assert.Equal(new[] { "2031-04", "2031-05", "2031-06" }, months.Select(m => m.GetProperty("month").GetString()));
        var april = months[0];
        Assert.Equal((1000m, 0m, 2000m, 0m), (Dec(april, "tuition"), Dec(april, "transport"), Dec(april, "admission"), Dec(april, "other")));
        Assert.Equal((3000m, 200m, 2800m, 1), (Dec(april, "settled"), Dec(april, "concession"), Dec(april, "collected"), april.GetProperty("receiptCount").GetInt32()));
        var may = months[1];
        Assert.Equal((0m, 300m, 0m, 150m), (Dec(may, "tuition"), Dec(may, "transport"), Dec(may, "admission"), Dec(may, "other")));
        Assert.Equal((450m, 0m, 450m, 1), (Dec(may, "settled"), Dec(may, "concession"), Dec(may, "collected"), may.GetProperty("receiptCount").GetInt32()));
        Assert.Equal(0m, Dec(months[2], "settled"));

        var totals = report.GetProperty("totals");
        Assert.Equal((3450m, 200m, 3250m), (Dec(totals, "settled"), Dec(totals, "concession"), Dec(totals, "collected")));
        var books = Assert.Single(report.GetProperty("byChargeType").EnumerateArray(), t => t.GetProperty("label").GetString() == "Books");
        Assert.Equal(150m, Dec(books, "amount"));

        // A whole academic year from the school's start month (April).
        var year = await OkAsync(Sa, $"/api/reports/collection-summary?schoolId={schoolId}&academicYear=2031-32");
        Assert.Equal(("2031-04-01", "2032-03-31", "2031-32"), (year.GetProperty("from").GetString(), year.GetProperty("to").GetString(), year.GetProperty("academicYear").GetString()));
        Assert.Equal(12, year.GetProperty("months").GetArrayLength());
        Assert.Equal(3250m, Dec(year.GetProperty("totals"), "collected"));
    }

    [Fact]
    public async Task Concession_report_lists_active_concessions_in_the_range()
    {
        var schoolId = await SummarySchoolAsync();

        var report = await OkAsync(Sa, $"/api/reports/concessions?schoolId={schoolId}&from=2031-04-01&to=2031-05-31");
        var row = Assert.Single(report.GetProperty("concessions").EnumerateArray());
        Assert.Equal((200m, 2800m, "2031-04-10"), (Dec(row, "concession"), Dec(row, "amountReceived"), row.GetProperty("paymentDate").GetString()));
        Assert.Equal(ApiFactory.SuperAdminUser, row.GetProperty("approvedBy").GetString());
        Assert.Equal(200m, Dec(report, "totalConcession"));
        Assert.Equal(200m, Dec(Assert.Single(report.GetProperty("byApprover").EnumerateArray()), "amount"));

        var may = await OkAsync(Sa, $"/api/reports/concessions?schoolId={schoolId}&from=2031-05-01&to=2031-05-31");
        Assert.Empty(may.GetProperty("concessions").EnumerateArray());
        Assert.Equal(0m, Dec(may, "totalConcession"));
    }

    // ------------------------------------------------------------------ class-wise dues + defaulters

    [Fact]
    public async Task Class_dues_and_defaulters_count_only_charges_due_and_receipts_dated_by_the_as_of_date()
    {
        var (schoolId, classA) = await NewSchoolAsync();
        var classB = await CreateClassAsync(_factory, schoolId);
        var (s1, s1No) = await NewStudentAsync(schoolId, classA, contactNo: "9876543210");
        var (s2, _) = await NewStudentAsync(schoolId, classA);
        var (s3, _) = await NewStudentAsync(schoolId, classB);
        await ChargeAsync(s1, "ct-tuition", "Tuition", 1000, "2031-04-05");
        await ChargeAsync(s1, "ct-tuition", "Tuition", 500, "2031-06-05");
        await ChargeAsync(s2, "ct-tuition", "Tuition", 800, "2031-04-05");
        await ChargeAsync(s3, "ct-tuition", "Tuition", 400, "2031-04-05");
        await PayAsync(Sa, s1, 600, Ist(2031, 4, 10));
        await PayAsync(Sa, s3, 400, Ist(2031, 4, 20));
        var voided = await PayAsync(Sa, s2, 800, Ist(2031, 4, 11));
        await VoidAsync(voided.GetProperty("id").GetString()!);

        (int Students, int WithDues, decimal Charged, decimal Collected, decimal Outstanding) Row(JsonElement report, string classId)
        {
            var row = report.GetProperty("classes").EnumerateArray().Single(c => c.GetProperty("classId").GetString() == classId);
            return (row.GetProperty("studentCount").GetInt32(), row.GetProperty("studentsWithDues").GetInt32(), Dec(row, "chargedToDate"), Dec(row, "collected"), Dec(row, "outstanding"));
        }

        var mid = await OkAsync(Sa, $"/api/reports/class-dues?schoolId={schoolId}&asOf=2031-04-15");
        Assert.Equal((2, 2, 1800m, 600m, 1200m), Row(mid, classA));
        Assert.Equal((1, 1, 400m, 0m, 400m), Row(mid, classB)); // s3 paid on the 20th, after the as-of date
        Assert.Equal(1600m, Dec(mid.GetProperty("totals"), "outstanding"));

        var later = await OkAsync(Sa, $"/api/reports/class-dues?schoolId={schoolId}&asOf=2031-07-01");
        Assert.Equal((2, 2, 2300m, 600m, 1700m), Row(later, classA));
        Assert.Equal((1, 0, 400m, 400m, 0m), Row(later, classB));

        var defaulters = await OkAsync(Sa, $"/api/reports/defaulters?schoolId={schoolId}&asOf=2031-07-01");
        var rows = defaulters.GetProperty("students").EnumerateArray().ToList();
        Assert.Equal(new[] { s1, s2 }.Order(), rows.Select(r => r.GetProperty("studentId").GetString()).Order());
        var first = rows.Single(r => r.GetProperty("studentId").GetString() == s1);
        Assert.Equal((900m, 1500m, 600m), (Dec(first, "outstanding"), Dec(first, "chargedToDate"), Dec(first, "collected")));
        Assert.Equal(("9876543210", $"Test Father {s1No}", "2031-04-05"), (first.GetProperty("contactNo").GetString(), first.GetProperty("fatherName").GetString(), first.GetProperty("oldestDueDate").GetString()));
        Assert.Equal(1700m, Dec(defaulters, "totalOutstanding"));

        // Drill-down into a class.
        var classBDefaulters = await OkAsync(Sa, $"/api/reports/defaulters?schoolId={schoolId}&asOf=2031-07-01&classId={classB}");
        Assert.Empty(classBDefaulters.GetProperty("students").EnumerateArray());
        Assert.Equal(classB, classBDefaulters.GetProperty("classId").GetString());
        Assert.False(string.IsNullOrEmpty(classBDefaulters.GetProperty("className").GetString()));
    }

    [Fact]
    public async Task Defaulter_report_as_of_today_matches_the_defaulters_dashboard()
    {
        var studentId = await CreateStudentAsync(_factory.Admin);
        await AddChargeAsync(_factory.Admin, studentId, 321, "2020-01-01");

        var dashboard = (await OkAsync(_factory.Admin, "/api/dashboards/defaulters")).EnumerateArray()
            .ToDictionary(d => d.GetProperty("studentId").GetString()!, d => Dec(d, "balance"));
        var report = (await OkAsync(_factory.Admin, "/api/reports/defaulters")).GetProperty("students").EnumerateArray()
            .ToDictionary(d => d.GetProperty("studentId").GetString()!, d => Dec(d, "outstanding"));

        Assert.Contains(studentId, report.Keys);
        Assert.Equal(dashboard.OrderBy(x => x.Key), report.OrderBy(x => x.Key));
    }

    // ------------------------------------------------------------------ access and validation

    [Fact]
    public async Task Staff_may_run_the_daily_collection_and_defaulters_only()
    {
        await OkAsync(_factory.Staff, "/api/reports/daily-collection");
        await OkAsync(_factory.Staff, "/api/reports/defaulters");
        foreach (var path in new[] { "collection-summary", "class-dues", "concessions" })
        {
            await AssertStatusAsync(await _factory.Staff.GetAsync($"/api/reports/{path}"), HttpStatusCode.Forbidden);
            await OkAsync(_factory.Admin, $"/api/reports/{path}");
        }
    }

    [Fact]
    public async Task Reports_of_another_school_are_refused_and_its_classes_are_unknown()
    {
        var (otherSchool, otherClass) = await NewSchoolAsync();
        foreach (var path in new[] { "daily-collection", "collection-summary", "class-dues", "defaulters", "concessions" })
        {
            await AssertStatusAsync(await _factory.Admin.GetAsync($"/api/reports/{path}?schoolId={otherSchool}"), HttpStatusCode.Forbidden);
            // Their own school id is fine.
            await OkAsync(_factory.Admin, $"/api/reports/{path}?schoolId={ApiFactory.SeedSchoolId}");
            // A SuperAdmin must pick a school, and it must exist.
            await AssertStatusAsync(await Sa.GetAsync($"/api/reports/{path}"), HttpStatusCode.BadRequest);
            await AssertStatusAsync(await Sa.GetAsync($"/api/reports/{path}?schoolId=no-such-school"), HttpStatusCode.NotFound);
            await OkAsync(Sa, $"/api/reports/{path}?schoolId={otherSchool}");
        }

        await AssertStatusAsync(await _factory.Admin.GetAsync($"/api/reports/defaulters?classId={otherClass}"), HttpStatusCode.NotFound);
        await AssertStatusAsync(await _factory.Staff.GetAsync($"/api/reports/defaulters?classId={otherClass}"), HttpStatusCode.NotFound);
        await AssertStatusAsync(await _factory.Admin.GetAsync("/api/reports/defaulters?classId=no-such-class"), HttpStatusCode.NotFound);
        await OkAsync(_factory.Admin, "/api/reports/defaulters?classId=cls-nur");
    }

    [Fact]
    public async Task Another_schools_receipts_never_appear()
    {
        var (otherSchool, otherClass) = await NewSchoolAsync();
        var (studentId, _) = await NewStudentAsync(otherSchool, otherClass);
        await ChargeAsync(studentId, "ct-books", "Books", 500, "2031-01-01");
        var payment = await PayAsync(Sa, studentId, 500, Ist(2031, 8, 14), concession: 0);

        var own = await OkAsync(_factory.Admin, "/api/reports/daily-collection?from=2031-08-14");
        Assert.DoesNotContain(own.GetProperty("receipts").EnumerateArray(), r => r.GetProperty("paymentId").GetString() == payment.GetProperty("id").GetString());
        var theirs = await OkAsync(Sa, $"/api/reports/daily-collection?schoolId={otherSchool}&from=2031-08-14");
        Assert.Single(theirs.GetProperty("receipts").EnumerateArray());
    }

    [Theory]
    [InlineData("daily-collection?from=2031-01-10&to=2031-01-09")]
    [InlineData("daily-collection?from=2031-01-01&to=2031-02-01")]
    [InlineData("daily-collection?from=10-01-2031")]
    [InlineData("collection-summary?from=2030-01-01&to=2031-01-02")]
    [InlineData("collection-summary?academicYear=last-year")]
    [InlineData("class-dues?asOf=2031-13-01")]
    [InlineData("concessions?to=yesterday")]
    public async Task Invalid_filters_are_rejected(string query)
        => await AssertStatusAsync(await _factory.Admin.GetAsync($"/api/reports/{query}"), HttpStatusCode.BadRequest);
}
