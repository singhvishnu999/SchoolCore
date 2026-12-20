using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Entities;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;
using static SchoolFeeBackend.Tests.Integration.StudentTestSupport;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>
/// "Start new academic year": preview defaults, promote/detain/left/graduate, old dues kept, new charges, runs once,
/// tenant isolation and atomicity. Every test builds its own school (2026-27, starting in April) so the seeded school is
/// never rolled over. The clock is frozen at 25 March 2027 (the whole 2026-27 year is due) unless a test says otherwise.
/// </summary>
[Collection(ApiCollection.Name)]
public class AcademicYearRolloverTests
{
    private const string PreviewUrl = "/api/academic-year/rollover/preview";
    private const string RolloverUrl = "/api/academic-year/rollover";
    private const string HistoryUrl = "/api/academic-year/rollovers";

    private readonly ApiFactory _factory;

    public AcademicYearRolloverTests(ApiFactory factory) => _factory = factory;

    /// <summary>A school with Nursery (400/month), LKG (500), Class 1 (600; the last class) and one transport area (300/month).</summary>
    /// <param name="Admin">The school's own Admin, or the shared SuperAdmin client when the school has none (never disposed here).</param>
    private sealed record TestSchool(string Id, string Nursery, string Lkg, string Class1, string Area, HttpClient Admin, bool OwnsAdmin) : IDisposable
    {
        public void Dispose()
        {
            if (OwnsAdmin) Admin.Dispose();
        }
    }

    private async Task<TestSchool> CreateTestSchoolAsync(bool withAdmin = true)
    {
        var schoolId = await CreateSchoolAsync(_factory);
        // Created out of order and with equal sort orders for LKG/Class 1: the class name decides between them.
        var class1 = await CreateNamedClassAsync(schoolId, "Class 1", 2);
        var nursery = await CreateNamedClassAsync(schoolId, "Nursery", 1);
        var lkg = await CreateNamedClassAsync(schoolId, "LKG", 2);
        await CreateFeeStructureAsync(_factory.SuperAdmin, nursery, 400, schoolId);
        await CreateFeeStructureAsync(_factory.SuperAdmin, lkg, 500, schoolId);
        await CreateFeeStructureAsync(_factory.SuperAdmin, class1, 600, schoolId);
        var area = $"Route {Guid.NewGuid():N}"[..14];
        var transport = await _factory.SuperAdmin.PostAsJsonAsync("/api/transport-fees", new { area, monthlyFee = 300, schoolId });
        await AssertStatusAsync(transport, HttpStatusCode.Created);

        HttpClient admin = _factory.SuperAdmin;
        if (withAdmin)
        {
            var user = await AuthTestHelpers.CreateUserAsync(_factory.SuperAdmin, "Admin", schoolId);
            admin = await _factory.LoginClientAsync(user.Username, user.Password);
        }

        return new TestSchool(schoolId, nursery, lkg, class1, area, admin, withAdmin);
    }

    private async Task<string> CreateNamedClassAsync(string schoolId, string name, int sortOrder)
    {
        var response = await _factory.SuperAdmin.PostAsJsonAsync("/api/students/classes", new { name, sortOrder, schoolId });
        await AssertStatusAsync(response, HttpStatusCode.Created);
        return (await ReadJsonAsync(response)).GetProperty("id").GetString()!;
    }

    private async Task<string> AddStudentAsync(TestSchool school, string classId, string? area = null)
    {
        var (id, _) = await CreateTestStudentAsync(_factory.SuperAdmin, classId, transportOpted: area is not null, transportArea: area, schoolId: school.Id);
        return id;
    }

    private static object Mappings(TestSchool s) => new object[]
    {
        new { fromClassId = s.Nursery, toClassId = s.Lkg },
        new { fromClassId = s.Lkg, toClassId = s.Class1 },
        new { fromClassId = s.Class1, toClassId = (string?)null },
    };

    private static object Body(TestSchool s, object? overrides = null, bool copyChargeRules = true, string? schoolId = null, object? classMappings = null,
        string expected = "2026-27", string target = "2027-28") => new
    {
        schoolId,
        expectedCurrentAcademicYear = expected,
        targetAcademicYear = target,
        classMappings = classMappings ?? Mappings(s),
        studentOverrides = overrides ?? Array.Empty<object>(),
        copyChargeRules,
    };

    private Task<List<StudentCharge>> ChargesAsync(string studentId)
        => _factory.WithDbAsync(db => db.StudentCharges.AsNoTracking().Where(c => c.StudentId == studentId).OrderBy(c => c.DueDate).ThenBy(c => c.ChargeTypeId).ToListAsync());

    private Task<Student> StudentAsync(string id) => _factory.WithDbAsync(db => db.Students.AsNoTracking().SingleAsync(s => s.Id == id));

    private Task<string> SchoolYearAsync(string schoolId)
        => _factory.WithDbAsync(db => db.Schools.Where(s => s.Id == schoolId).Select(s => s.CurrentAcademicYear).SingleAsync());

    // ---------------------------------------------------------------- preview

    [Fact]
    public async Task Preview_maps_each_class_to_the_next_and_the_last_to_alumni_with_balances()
    {
        using var school = await CreateTestSchoolAsync();
        using var frozen = _factory.FreezeClock(Ist(2027, 3, 25));
        var nurseryStudent = await AddStudentAsync(school, school.Nursery);
        var lastClassStudent = await AddStudentAsync(school, school.Class1, school.Area);
        await CreatePaymentAsync(school.Admin, nurseryStudent, 1000);

        var response = await school.Admin.GetAsync(PreviewUrl);
        await AssertStatusAsync(response, HttpStatusCode.OK);
        var preview = await ReadJsonAsync(response);

        Assert.Equal("2026-27", preview.GetProperty("currentAcademicYear").GetString());
        Assert.Equal("2027-28", preview.GetProperty("targetAcademicYear").GetString());
        Assert.Equal("2027-04-01", preview.GetProperty("newYearStartDate").GetString());

        var classes = preview.GetProperty("classes").EnumerateArray().ToList();
        Assert.Equal(new[] { "Nursery", "LKG", "Class 1" }, classes.Select(c => c.GetProperty("className").GetString()));
        Assert.Equal(new[] { school.Lkg, school.Class1, null }, classes.Select(c => c.GetProperty("nextClassId").GetString()));
        Assert.Equal(new[] { 1, 0, 1 }, classes.Select(c => c.GetProperty("studentCount").GetInt32()));

        var students = preview.GetProperty("students").EnumerateArray().ToDictionary(s => s.GetProperty("studentId").GetString()!);
        Assert.Equal(2, students.Count);
        Assert.Equal("Promote", students[nurseryStudent].GetProperty("defaultAction").GetString());
        Assert.Equal("Graduate", students[lastClassStudent].GetProperty("defaultAction").GetString());
        // Whole 2026-27 year: 12 x 400 - 1000 paid; 12 x (600 + 300 transport).
        Assert.Equal(3800m, students[nurseryStudent].GetProperty("outstandingBalance").GetDecimal());
        Assert.Equal(10800m, students[lastClassStudent].GetProperty("outstandingBalance").GetDecimal());
        Assert.Equal(school.Area, students[lastClassStudent].GetProperty("transportArea").GetString());
        Assert.Equal(14600m, preview.GetProperty("totalOutstanding").GetDecimal());
        Assert.Empty((await ReadJsonAsync(await school.Admin.GetAsync(HistoryUrl))).EnumerateArray());
    }

    [Fact]
    public async Task Preview_warns_about_a_target_class_without_fee_structure_and_an_early_run()
    {
        using var school = await CreateTestSchoolAsync(withAdmin: false);
        var extra = await CreateNamedClassAsync(school.Id, "Class 2", 3);
        using var frozen = _factory.FreezeClock(Ist(2026, 12, 20));
        await AddStudentAsync(school, school.Class1);

        var preview = await ReadJsonAsync(await _factory.SuperAdmin.GetAsync($"{PreviewUrl}?schoolId={school.Id}"));
        var classes = preview.GetProperty("classes").EnumerateArray().ToList();
        Assert.Equal(extra, classes.Single(c => c.GetProperty("classId").GetString() == school.Class1).GetProperty("nextClassId").GetString());
        var warnings = preview.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()!).ToList();
        Assert.Contains(warnings, w => w.Contains("Class 2 has no fee structure"));
        Assert.Contains(warnings, w => w.Contains("more than two months"));
    }

    // ---------------------------------------------------------------- execute

    [Fact]
    public async Task Rollover_promotes_detains_graduates_and_marks_left_and_keeps_old_dues()
    {
        using var school = await CreateTestSchoolAsync();
        using var frozen = _factory.FreezeClock(Ist(2027, 3, 25));
        var promoted = await AddStudentAsync(school, school.Nursery, school.Area);
        var detained = await AddStudentAsync(school, school.Nursery);
        var leaving = await AddStudentAsync(school, school.Lkg, school.Area);
        var graduating = await AddStudentAsync(school, school.Class1);
        var alreadyLeft = await AddStudentAsync(school, school.Lkg);
        await AssertStatusAsync(await school.Admin.PutAsJsonAsync($"/api/students/{alreadyLeft}", TestStudentBody((await StudentAsync(alreadyLeft)).AdmissionNo, school.Lkg, status: "Left")), HttpStatusCode.OK);

        var payment = await CreatePaymentAsync(school.Admin, promoted, 2500);
        var chargesBefore = new Dictionary<string, List<StudentCharge>>();
        foreach (var id in new[] { promoted, detained, leaving, graduating, alreadyLeft }) chargesBefore[id] = await ChargesAsync(id);
        var ledgerBefore = await GetLedgerAsync(school.Admin, promoted);
        var feeBefore = await GetFeeStatusAsync(school.Admin, promoted);
        Assert.Equal(12 * 700m - 2500m, feeBefore.Balance);

        var response = await school.Admin.PostAsJsonAsync(RolloverUrl, Body(school, new object[]
        {
            new { studentId = detained, action = "Detain" },
            new { studentId = leaving, action = "Leave" },
        }));
        await AssertStatusAsync(response, HttpStatusCode.OK);
        var result = await ReadJsonAsync(response);
        Assert.Equal("2026-27", result.GetProperty("fromYear").GetString());
        Assert.Equal("2027-28", result.GetProperty("toYear").GetString());
        Assert.Equal(1, result.GetProperty("promotedCount").GetInt32());
        Assert.Equal(1, result.GetProperty("detainedCount").GetInt32());
        Assert.Equal(1, result.GetProperty("graduatedCount").GetInt32());
        Assert.Equal(1, result.GetProperty("leftCount").GetInt32());
        // Old dues of the 4 Active students: (8400 - 2500) + 4800 + 12 x 800 + 12 x 600 (the already-Left student is not counted).
        Assert.Equal(5900m + 4800m + 9600m + 7200m, result.GetProperty("oldDuesCarriedForward").GetDecimal());
        // Promoted: 12 tuition + 12 transport; detained: 12 tuition.
        Assert.Equal(36, result.GetProperty("chargesCreated").GetInt32());

        Assert.Equal("2027-28", await SchoolYearAsync(school.Id));
        var p = await StudentAsync(promoted);
        Assert.Equal((school.Lkg, "LKG", "Active"), (p.ClassId, p.ClassName, p.Status));
        var d = await StudentAsync(detained);
        Assert.Equal((school.Nursery, "Active"), (d.ClassId, d.Status));
        var l = await StudentAsync(leaving);
        Assert.Equal((school.Lkg, "Left"), (l.ClassId, l.Status));
        var g = await StudentAsync(graduating);
        Assert.Equal((school.Class1, "Alumni"), (g.ClassId, g.Status));
        Assert.Equal("Left", (await StudentAsync(alreadyLeft)).Status);

        // Old-year charges are untouched (same ids, amounts, dates, statuses) for everyone.
        foreach (var (id, before) in chargesBefore)
        {
            var oldYear = (await ChargesAsync(id)).Where(c => c.DueDate < new DateOnly(2027, 4, 1)).ToList();
            Assert.Equal(before.Select(c => (c.Id, c.Amount, c.DueDate, c.Status, c.AcademicYear)), oldYear.Select(c => (c.Id, c.Amount, c.DueDate, c.Status, c.AcademicYear)));
        }

        // New year: promoted student pays the LKG fee and transport, April 2027 - March 2028, due on the 5th.
        var promotedNew = (await ChargesAsync(promoted)).Where(c => c.DueDate >= new DateOnly(2027, 4, 1)).ToList();
        var tuition = promotedNew.Where(c => c.ChargeTypeId == "ct-tuition").ToList();
        var transport = promotedNew.Where(c => c.ChargeTypeId == "ct-transport").ToList();
        Assert.Equal(12, tuition.Count);
        Assert.All(tuition, c => Assert.Equal((500m, "2027-28", "Active"), (c.Amount, c.AcademicYear, c.Status)));
        Assert.Equal(new DateOnly(2027, 4, 5), tuition.First().DueDate);
        Assert.Equal(new DateOnly(2028, 3, 5), tuition.Last().DueDate);
        Assert.Equal(12, transport.Count);
        Assert.All(transport, c => Assert.Equal(300m, c.Amount));

        var detainedNew = (await ChargesAsync(detained)).Where(c => c.DueDate >= new DateOnly(2027, 4, 1)).ToList();
        Assert.Equal(12, detainedNew.Count);
        Assert.All(detainedNew, c => Assert.Equal((400m, "ct-tuition"), (c.Amount, c.ChargeTypeId)));

        // Left and Alumni students get nothing new.
        foreach (var id in new[] { leaving, graduating, alreadyLeft })
        {
            Assert.DoesNotContain(await ChargesAsync(id), c => c.DueDate >= new DateOnly(2027, 4, 1));
        }

        // The payment and its allocations are unchanged; still nothing new due on 25 March 2027.
        var ledgerAfter = await GetLedgerAsync(school.Admin, promoted);
        var paymentAfter = ledgerAfter.Payments.Single();
        Assert.Equal(payment.GetProperty("id").GetString(), paymentAfter.Id);
        Assert.Equal("Active", paymentAfter.Status);
        Assert.Equal(ledgerBefore.Payments.Single().Allocations, paymentAfter.Allocations);
        Assert.Equal(feeBefore, await GetFeeStatusAsync(school.Admin, promoted));

        // In April 2027 the balance is the old dues plus April's new charges.
        using (_factory.FreezeClock(Ist(2027, 4, 10)))
        {
            Assert.Equal(5900m + 500m + 300m, (await GetFeeStatusAsync(school.Admin, promoted)).Balance);
            Assert.Equal(12 * 800m, (await GetFeeStatusAsync(school.Admin, leaving)).Balance);
        }

        // History and audit: one summary entry, the students' changes, and no entry per generated charge.
        var history = (await ReadJsonAsync(await school.Admin.GetAsync(HistoryUrl))).EnumerateArray().ToList();
        Assert.Equal("2027-28", Assert.Single(history).GetProperty("toYear").GetString());
        var audit = await _factory.WithDbAsync(db => db.AuditLogEntries.AsNoTracking().Where(a => a.SchoolId == school.Id).ToListAsync());
        var summary = Assert.Single(audit, a => a.TableName == "schools");
        Assert.Equal(("current_academic_year", "2026-27", "2027-28"), (summary.Field, summary.OldValue, summary.NewValue));
        Assert.Contains("1 promoted, 1 detained, 1 graduated, 1 marked left", summary.Reason);
        Assert.Contains(audit, a => a.RecordId == promoted && a.Field == "class" && a.OldValue == "Nursery" && a.NewValue == "LKG" && a.Reason!.Contains("2027-28"));
        Assert.Contains(audit, a => a.RecordId == graduating && a.Field == "status" && a.NewValue == "Alumni");
        Assert.Contains(audit, a => a.RecordId == leaving && a.Field == "status" && a.NewValue == "Left");
        var newChargeIds = promotedNew.Concat(detainedNew).Select(c => c.Id).ToHashSet();
        Assert.DoesNotContain(audit, a => newChargeIds.Contains(a.RecordId));
    }

    [Fact]
    public async Task Rollover_runs_only_once_for_a_year()
    {
        using var school = await CreateTestSchoolAsync();
        using var frozen = _factory.FreezeClock(Ist(2027, 3, 25));
        var student = await AddStudentAsync(school, school.Nursery);

        await AssertStatusAsync(await school.Admin.PostAsJsonAsync(RolloverUrl, Body(school)), HttpStatusCode.OK);
        var chargesAfterFirst = (await ChargesAsync(student)).Count;

        // The same request again (a double click, a resubmitted form): refused, nothing changes.
        var again = await school.Admin.PostAsJsonAsync(RolloverUrl, Body(school));
        await AssertStatusAsync(again, HttpStatusCode.Conflict);
        Assert.Contains("2027-28", (await ReadJsonAsync(again)).GetProperty("message").GetString());
        Assert.Equal(chargesAfterFirst, (await ChargesAsync(student)).Count);
        Assert.Equal(school.Lkg, (await StudentAsync(student)).ClassId);

        // Even with the school's year edited back by hand, 2027-28 cannot be started a second time.
        await _factory.WithDbAsync(async db =>
        {
            var s = await db.Schools.SingleAsync(x => x.Id == school.Id);
            s.CurrentAcademicYear = "2026-2027";
            await db.SaveChangesAsync();
        });
        var replay = await school.Admin.PostAsJsonAsync(RolloverUrl, Body(school, classMappings: new object[]
        {
            new { fromClassId = school.Lkg, toClassId = school.Class1 },
        }));
        await AssertStatusAsync(replay, HttpStatusCode.Conflict);
        Assert.Equal(school.Lkg, (await StudentAsync(student)).ClassId);

        // The preview now proposes the following year and shows the last run.
        await _factory.WithDbAsync(async db =>
        {
            var s = await db.Schools.SingleAsync(x => x.Id == school.Id);
            s.CurrentAcademicYear = "2027-28";
            await db.SaveChangesAsync();
        });
        var preview = await ReadJsonAsync(await school.Admin.GetAsync(PreviewUrl));
        Assert.Equal("2028-29", preview.GetProperty("targetAcademicYear").GetString());
        Assert.Equal("2027-28", Assert.Single((await ReadJsonAsync(await school.Admin.GetAsync(HistoryUrl))).EnumerateArray()).GetProperty("toYear").GetString());
    }

    [Fact]
    public async Task Two_rollovers_at_once_run_exactly_one()
    {
        using var school = await CreateTestSchoolAsync();
        using var frozen = _factory.FreezeClock(Ist(2027, 3, 25));
        var student = await AddStudentAsync(school, school.Nursery);

        var responses = await Task.WhenAll(
            school.Admin.PostAsJsonAsync(RolloverUrl, Body(school)),
            _factory.SuperAdmin.PostAsJsonAsync(RolloverUrl, Body(school, schoolId: school.Id)));

        Assert.Equal(new[] { HttpStatusCode.Conflict, HttpStatusCode.OK }, responses.Select(r => r.StatusCode).OrderBy(c => c.ToString()));
        Assert.Equal(12, (await ChargesAsync(student)).Count(c => c.AcademicYear == "2027-28"));
        Assert.Equal(1, await _factory.WithDbAsync(db => db.AcademicYearRollovers.CountAsync(r => r.SchoolId == school.Id)));
    }

    [Fact]
    public async Task Charge_rules_are_copied_into_the_new_year_and_charged_when_asked()
    {
        using var school = await CreateTestSchoolAsync();
        using var frozen = _factory.FreezeClock(Ist(2027, 3, 25));
        var rule = await _factory.SuperAdmin.PostAsJsonAsync("/api/charge-rules", new
        {
            schoolId = school.Id, classId = (string?)null, className = "All", chargeTypeId = "ct-exam", chargeTypeName = "Exam Fee",
            monthIndex = 7, amount = 250, mandatory = true, remarks = "Half-yearly exam", academicYear = "2026-27",
        });
        await AssertStatusAsync(rule, HttpStatusCode.Created);
        var copied = await AddStudentAsync(school, school.Nursery);

        var response = await school.Admin.PostAsJsonAsync(RolloverUrl, Body(school));
        await AssertStatusAsync(response, HttpStatusCode.OK);
        Assert.Equal(1, (await ReadJsonAsync(response)).GetProperty("chargeRulesCopied").GetInt32());

        var rules = await _factory.WithDbAsync(db => db.ChargeRules.AsNoTracking().Where(r => r.SchoolId == school.Id).OrderBy(r => r.AcademicYear).ToListAsync());
        Assert.Equal(new[] { "2026-27", "2027-28" }, rules.Select(r => r.AcademicYear));
        var exam = Assert.Single(await ChargesAsync(copied), c => c.ChargeTypeId == "ct-exam" && c.AcademicYear == "2027-28");
        Assert.Equal((250m, new DateOnly(2027, 10, 5)), (exam.Amount, exam.DueDate));
    }

    [Fact]
    public async Task Without_copying_rules_the_new_year_gets_no_rule_charges()
    {
        using var school = await CreateTestSchoolAsync();
        using var frozen = _factory.FreezeClock(Ist(2027, 3, 25));
        await AssertStatusAsync(await _factory.SuperAdmin.PostAsJsonAsync("/api/charge-rules", new
        {
            schoolId = school.Id, classId = (string?)null, className = "All", chargeTypeId = "ct-exam", chargeTypeName = "Exam Fee",
            monthIndex = 7, amount = 250, mandatory = true, academicYear = "2026-27",
        }), HttpStatusCode.Created);
        var student = await AddStudentAsync(school, school.Nursery);

        await AssertStatusAsync(await school.Admin.PostAsJsonAsync(RolloverUrl, Body(school, copyChargeRules: false)), HttpStatusCode.OK);
        Assert.DoesNotContain(await ChargesAsync(student), c => c.ChargeTypeId == "ct-exam" && c.AcademicYear == "2027-28");
        Assert.Equal(1, await _factory.WithDbAsync(db => db.ChargeRules.CountAsync(r => r.SchoolId == school.Id)));
    }

    [Fact]
    public async Task A_month_already_charged_in_the_new_year_is_not_charged_twice()
    {
        using var school = await CreateTestSchoolAsync();
        using var frozen = _factory.FreezeClock(Ist(2027, 3, 25));
        var student = await AddStudentAsync(school, school.Nursery);
        await AssertStatusAsync(await school.Admin.PostAsJsonAsync($"/api/students/{student}/charges", new
        {
            chargeTypeId = "ct-tuition", chargeTypeName = "Tuition", amount = 450, dueDate = "2027-04-05", academicYear = "2027-28",
        }), HttpStatusCode.Created);

        await AssertStatusAsync(await school.Admin.PostAsJsonAsync(RolloverUrl, Body(school)), HttpStatusCode.OK);
        var april = (await ChargesAsync(student)).Where(c => c.ChargeTypeId == "ct-tuition" && c.DueDate.Year == 2027 && c.DueDate.Month == 4).ToList();
        Assert.Equal(450m, Assert.Single(april).Amount);
    }

    // ---------------------------------------------------------------- validation and atomicity

    [Fact]
    public async Task Invalid_requests_are_rejected_and_change_nothing()
    {
        using var school = await CreateTestSchoolAsync();
        using var frozen = _factory.FreezeClock(Ist(2027, 3, 25));
        var student = await AddStudentAsync(school, school.Nursery);
        var other = await CreateSchoolAsync(_factory);
        var otherClass = await CreateNamedClassAsync(other, "Class 9", 1);
        var (otherStudent, _) = await CreateTestStudentAsync(_factory.SuperAdmin, otherClass, schoolId: other);

        var cases = new (object Body, HttpStatusCode Status)[]
        {
            (Body(school, target: "2028-29"), HttpStatusCode.BadRequest),
            (Body(school, expected: "2025-26"), HttpStatusCode.Conflict),
            (Body(school, classMappings: new object[] { new { fromClassId = school.Lkg, toClassId = school.Class1 } }), HttpStatusCode.BadRequest),
            (Body(school, classMappings: new object[] { new { fromClassId = school.Nursery, toClassId = otherClass } }), HttpStatusCode.BadRequest),
            (Body(school, overrides: new object[] { new { studentId = student, action = "Expel" } }), HttpStatusCode.BadRequest),
            (Body(school, overrides: new object[] { new { studentId = otherStudent, action = "Detain" } }), HttpStatusCode.BadRequest),
        };

        foreach (var (body, status) in cases)
        {
            await AssertStatusAsync(await school.Admin.PostAsJsonAsync(RolloverUrl, body), status);
        }

        Assert.Equal("2026-27", await SchoolYearAsync(school.Id));
        Assert.Equal(school.Nursery, (await StudentAsync(student)).ClassId);
        Assert.Equal(12, (await ChargesAsync(student)).Count);
        Assert.Equal(otherClass, (await StudentAsync(otherStudent)).ClassId);
        Assert.Equal("2026-27", await SchoolYearAsync(other));
    }

    [Fact]
    public async Task A_failure_late_in_the_rollover_rolls_everything_back()
    {
        using var school = await CreateTestSchoolAsync();
        using var frozen = _factory.FreezeClock(Ist(2027, 3, 25));
        var first = await AddStudentAsync(school, school.Nursery);
        var second = await AddStudentAsync(school, school.Lkg);
        // Old dues of 2 x 6,000,000,000 do not fit the history row's numeric(12,2): its insert, the last step, fails.
        await AddChargeAsync(school.Admin, first, 6_000_000_000m, "2027-01-10");
        await AddChargeAsync(school.Admin, second, 6_000_000_000m, "2027-01-10");
        var chargesBefore = (await ChargesAsync(first)).Count + (await ChargesAsync(second)).Count;
        var auditBefore = await _factory.WithDbAsync(db => db.AuditLogEntries.CountAsync(a => a.SchoolId == school.Id));

        var response = await school.Admin.PostAsJsonAsync(RolloverUrl, Body(school));
        await AssertStatusAsync(response, HttpStatusCode.BadRequest);

        Assert.Equal("2026-27", await SchoolYearAsync(school.Id));
        Assert.Equal((school.Nursery, "Active"), ((await StudentAsync(first)).ClassId, (await StudentAsync(first)).Status));
        Assert.Equal(school.Lkg, (await StudentAsync(second)).ClassId);
        Assert.Equal(chargesBefore, (await ChargesAsync(first)).Count + (await ChargesAsync(second)).Count);
        Assert.Equal(auditBefore, await _factory.WithDbAsync(db => db.AuditLogEntries.CountAsync(a => a.SchoolId == school.Id)));
        Assert.Equal(0, await _factory.WithDbAsync(db => db.AcademicYearRollovers.CountAsync(r => r.SchoolId == school.Id)));
    }

    // ---------------------------------------------------------------- access

    [Fact]
    public async Task Staff_cannot_preview_or_run_a_rollover()
    {
        await AssertStatusAsync(await _factory.Staff.GetAsync(PreviewUrl), HttpStatusCode.Forbidden);
        await AssertStatusAsync(await _factory.Staff.GetAsync(HistoryUrl), HttpStatusCode.Forbidden);
        await AssertStatusAsync(await _factory.Staff.PostAsJsonAsync(RolloverUrl, new
        {
            expectedCurrentAcademicYear = "2026-27", targetAcademicYear = "2027-28", classMappings = Array.Empty<object>(), copyChargeRules = false,
        }), HttpStatusCode.Forbidden);
        Assert.Equal(0, await _factory.WithDbAsync(db => db.AcademicYearRollovers.CountAsync(r => r.SchoolId == ApiFactory.SeedSchoolId)));
    }

    [Fact]
    public async Task An_admin_cannot_touch_another_school_and_a_superadmin_must_name_one()
    {
        using var school = await CreateTestSchoolAsync(withAdmin: false);
        using var frozen = _factory.FreezeClock(Ist(2027, 3, 25));
        var student = await AddStudentAsync(school, school.Nursery);

        // The seeded school's Admin naming this school: 403, whether or not it exists.
        await AssertStatusAsync(await _factory.Admin.GetAsync($"{PreviewUrl}?schoolId={school.Id}"), HttpStatusCode.Forbidden);
        await AssertStatusAsync(await _factory.Admin.GetAsync($"{HistoryUrl}?schoolId={school.Id}"), HttpStatusCode.Forbidden);
        await AssertStatusAsync(await _factory.Admin.PostAsJsonAsync(RolloverUrl, Body(school, schoolId: school.Id)), HttpStatusCode.Forbidden);
        await AssertStatusAsync(await _factory.Admin.GetAsync($"{PreviewUrl}?schoolId=no-such-school"), HttpStatusCode.Forbidden);
        Assert.Equal("2026-27", await SchoolYearAsync(school.Id));
        Assert.Equal(school.Nursery, (await StudentAsync(student)).ClassId);

        // SuperAdmin: a school is required, an unknown one is 404, and any school can be rolled over.
        await AssertStatusAsync(await _factory.SuperAdmin.GetAsync(PreviewUrl), HttpStatusCode.BadRequest);
        await AssertStatusAsync(await _factory.SuperAdmin.PostAsJsonAsync(RolloverUrl, Body(school)), HttpStatusCode.BadRequest);
        await AssertStatusAsync(await _factory.SuperAdmin.GetAsync($"{PreviewUrl}?schoolId=no-such-school"), HttpStatusCode.NotFound);
        await AssertStatusAsync(await _factory.SuperAdmin.PostAsJsonAsync(RolloverUrl, Body(school, schoolId: "no-such-school")), HttpStatusCode.NotFound);
        await AssertStatusAsync(await _factory.SuperAdmin.PostAsJsonAsync(RolloverUrl, Body(school, schoolId: school.Id)), HttpStatusCode.OK);
        Assert.Equal("2027-28", await SchoolYearAsync(school.Id));
        Assert.Equal(school.Lkg, (await StudentAsync(student)).ClassId);
        Assert.Equal("vishnu.admin", await _factory.WithDbAsync(db => db.AcademicYearRollovers.Where(r => r.SchoolId == school.Id).Select(r => r.RunBy).SingleAsync()));

        // The seeded school was not touched by any of this.
        Assert.NotEqual("2027-28", await SchoolYearAsync(ApiFactory.SeedSchoolId));
    }
}
