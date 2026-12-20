using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Entities;
using SchoolFeeBackend.Tests.Infrastructure;
using static SchoolFeeBackend.Tests.Infrastructure.ApiHelpers;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>
/// A brand-new production installation: Production environment on an empty database, so no demo seed runs and the only
/// account is the bootstrap SuperAdmin. Startup must still create the built-in charge types, and a school must be
/// set up end to end through the API (school, class, fee structure, transport, Admin, student, charges, payment).
/// Own host and database; settings are passed with UseSetting only (never process-wide environment variables).
/// </summary>
public sealed class ProductionSchoolSetupTests : IClassFixture<ProductionSchoolSetupTests.EmptyProductionHost>
{
    private readonly EmptyProductionHost _host;

    public ProductionSchoolSetupTests(EmptyProductionHost host) => _host = host;

    public sealed class EmptyProductionHost : IAsyncLifetime
    {
        public const string OwnerPassword = "SetupOwner1";
        private readonly TestDatabase _database = new();
        public string OwnerUsername { get; } = $"owner_{Guid.NewGuid():N}"[..20];
        public WebApplicationFactory<Program> Factory { get; private set; } = default!;

        public async Task InitializeAsync()
        {
            await _database.CreateAsync();
            Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.UseSetting("ConnectionStrings:DefaultConnection", _database.ConnectionString);
                builder.UseSetting("Jwt:Key", Convert.ToBase64String(Guid.NewGuid().ToByteArray()) + Convert.ToBase64String(Guid.NewGuid().ToByteArray()));
                builder.UseSetting("Bootstrap:SuperAdminUsername", OwnerUsername);
                builder.UseSetting("Bootstrap:SuperAdminPassword", OwnerPassword);
            });
            // Starts the host: migrations, bootstrap SuperAdmin and built-in charge types run here.
            using var probe = CreateClient();
            (await probe.GetAsync("/api/health")).EnsureSuccessStatusCode();
        }

        /// <summary>HTTPS (the production auth cookie is Secure), with a cookie jar.</summary>
        public HttpClient CreateClient() => Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost/"),
            HandleCookies = true,
            AllowAutoRedirect = false,
        });

        public async Task<HttpClient> LoginAsync(string username, string password)
        {
            var client = CreateClient();
            var response = await client.PostAsJsonAsync("/api/auth/login", new { username, password });
            await AssertStatusAsync(response, HttpStatusCode.OK);
            return client;
        }

        public async Task<T> WithDbAsync<T>(Func<SchoolFeeContext, Task<T>> action)
        {
            using var scope = ApiFactory.CreateTrustedScope(Factory.Services);
            return await action(scope.ServiceProvider.GetRequiredService<SchoolFeeContext>());
        }

        public async Task DisposeAsync()
        {
            try
            {
                await Factory.DisposeAsync();
            }
            finally
            {
                await _database.DropAsync();
            }
        }
    }

    private static string AcademicYearToday()
    {
        var today = SchoolClock.System.Today;
        var start = today.Month < 4 ? today.Year - 1 : today.Year;
        return $"{start}-{(start + 1) % 100:00}";
    }

    private static async Task<string> PostForIdAsync(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body);
        await AssertStatusAsync(response, HttpStatusCode.Created);
        return (await ReadJsonAsync(response)).GetProperty("id").GetString()!;
    }

    [Fact]
    public async Task Startup_creates_the_built_in_charge_types_and_no_demo_data()
    {
        using var owner = await _host.LoginAsync(_host.OwnerUsername, EmptyProductionHost.OwnerPassword);
        var types = await ReadJsonAsync(await owner.GetAsync("/api/charge-types"));
        var byId = types.EnumerateArray().ToDictionary(t => t.GetProperty("id").GetString()!, t => t);

        Assert.Equal("Tuition", byId[BuiltInChargeTypes.TuitionId].GetProperty("name").GetString());
        Assert.True(byId[BuiltInChargeTypes.TuitionId].GetProperty("isRecurringMonthly").GetBoolean());
        Assert.Equal("Transport", byId[BuiltInChargeTypes.TransportId].GetProperty("name").GetString());
        Assert.Equal("Admission Fee", byId[BuiltInChargeTypes.AdmissionId].GetProperty("name").GetString());
        Assert.False(byId[BuiltInChargeTypes.AdmissionId].GetProperty("isRecurringMonthly").GetBoolean());

        // Only the built-ins: the demo types (exam, uniform, books), demo schools and demo accounts are Development-only.
        Assert.DoesNotContain("ct-exam", byId.Keys);
        Assert.False(await _host.WithDbAsync(db => db.Students.AnyAsync()));
        Assert.Equal(1, await _host.WithDbAsync(db => db.AppUsers.CountAsync()));
    }

    [Fact]
    public async Task Ensuring_the_built_in_charge_types_again_changes_nothing()
    {
        var created = await _host.WithDbAsync(db => Task.FromResult(SeedData.EnsureBuiltInChargeTypes(db)));

        Assert.Empty(created);
        var ids = await _host.WithDbAsync(db => db.ChargeTypes.Select(t => t.Id).ToListAsync());
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(BuiltInChargeTypes.All, builtIn => Assert.Single(ids, builtIn.Id));
    }

    [Fact]
    public async Task A_missing_built_in_is_recreated_but_never_duplicates_a_user_type_of_the_same_name()
    {
        // Simulates a database where the admission type is missing and someone created "admission fee" by hand.
        await _host.WithDbAsync(async db =>
        {
            db.ChargeTypes.Remove(await db.ChargeTypes.SingleAsync(t => t.Id == BuiltInChargeTypes.AdmissionId));
            db.ChargeTypes.Add(new ChargeType { Id = "custom-admission", Name = "admission fee", IsRecurringMonthly = false });
            await db.SaveChangesAsync();
            return 0;
        });
        try
        {
            var created = await _host.WithDbAsync(db => Task.FromResult(SeedData.EnsureBuiltInChargeTypes(db)));
            Assert.Empty(created);
            Assert.False(await _host.WithDbAsync(db => db.ChargeTypes.AnyAsync(t => t.Id == BuiltInChargeTypes.AdmissionId)));

            await _host.WithDbAsync(async db =>
            {
                db.ChargeTypes.Remove(await db.ChargeTypes.SingleAsync(t => t.Id == "custom-admission"));
                await db.SaveChangesAsync();
                return 0;
            });
            created = await _host.WithDbAsync(db => Task.FromResult(SeedData.EnsureBuiltInChargeTypes(db)));
            Assert.Equal(new[] { BuiltInChargeTypes.AdmissionId }, created);
        }
        finally
        {
            await _host.WithDbAsync(db => Task.FromResult(SeedData.EnsureBuiltInChargeTypes(db)));
        }
    }

    [Fact]
    public async Task Built_in_charge_types_cannot_be_deleted()
    {
        using var owner = await _host.LoginAsync(_host.OwnerUsername, EmptyProductionHost.OwnerPassword);
        foreach (var builtIn in BuiltInChargeTypes.All)
        {
            var response = await owner.DeleteAsync($"/api/charge-types/{builtIn.Id}");
            await AssertStatusAsync(response, HttpStatusCode.Conflict);
            Assert.Contains("built in", (await ReadJsonAsync(response)).GetProperty("message").GetString());
        }
    }

    [Fact]
    public async Task A_school_is_set_up_end_to_end_on_a_fresh_production_database()
    {
        var academicYear = AcademicYearToday();
        var academicStart = new DateOnly(int.Parse(academicYear[..4]), 4, 1);
        using var owner = await _host.LoginAsync(_host.OwnerUsername, EmptyProductionHost.OwnerPassword);

        // School, class, fee structure, transport area: what the setup wizard saves, in its order.
        var schoolId = await PostForIdAsync(owner, "/api/schools", new
        {
            name = "Prod Setup School",
            address = "Main Road",
            academicYearStartMonth = 4,
            currentAcademicYear = academicYear,
            status = "Active",
        });
        var classId = await PostForIdAsync(owner, "/api/students/classes", new { name = "Class 1", sortOrder = 1, schoolId });
        await PostForIdAsync(owner, "/api/fee-structures", new { classId, className = "Class 1", monthlyTuitionFee = 750m, schoolId });
        await PostForIdAsync(owner, "/api/transport-fees", new { area = "North Zone", monthlyFee = 300m, schoolId });

        // An exam charge rule, written with the other academic-year spelling, still applies.
        var examTypeId = await PostForIdAsync(owner, "/api/charge-types", new { name = "Exam Fee", isRecurringMonthly = false });
        await PostForIdAsync(owner, "/api/charge-rules", new
        {
            schoolId, classId = (string?)null, className = "All", chargeTypeId = examTypeId, chargeTypeName = "Exam Fee",
            monthIndex = 6, amount = 400m, mandatory = true, remarks = "Half-yearly exam",
            academicYear = $"{academicStart.Year}-{academicStart.Year + 1}",
        });

        const string adminPassword = "SchoolAdmin1";
        var adminName = $"prod.admin.{Guid.NewGuid():N}"[..20];
        await PostForIdAsync(owner, "/api/users", new { username = adminName, password = adminPassword, role = "Admin", schoolId });

        // The new Admin enrols a student and collects a payment.
        using var admin = await _host.LoginAsync(adminName, adminPassword);
        var studentResponse = await admin.PostAsJsonAsync("/api/students", new
        {
            admissionNo = 1,
            name = "First Student",
            classId,
            className = "Class 1",
            transportOpted = true,
            transportArea = "North Zone",
            admissionFee = 1000m,
            birthCertificateSubmitted = false,
            aadhaarSubmitted = false,
            fatherName = "First Father",
            admissionDate = IsoDate.ToText(academicStart),
            status = "Active",
        });
        await AssertStatusAsync(studentResponse, HttpStatusCode.Created);
        var studentId = (await ReadJsonAsync(studentResponse)).GetProperty("id").GetString()!;

        var ledger = await ReadJsonAsync(await admin.GetAsync($"/api/students/{studentId}/ledger"));
        var charges = ledger.GetProperty("charges").EnumerateArray().ToList();
        string TypeOf(JsonElement c) => c.GetProperty("chargeTypeId").GetString()!;
        Assert.Equal(12, charges.Count(c => TypeOf(c) == BuiltInChargeTypes.TuitionId && c.GetProperty("amount").GetDecimal() == 750m));
        Assert.Equal(12, charges.Count(c => TypeOf(c) == BuiltInChargeTypes.TransportId && c.GetProperty("amount").GetDecimal() == 300m));
        Assert.Single(charges, c => TypeOf(c) == BuiltInChargeTypes.AdmissionId && c.GetProperty("amount").GetDecimal() == 1000m);
        Assert.Single(charges, c => TypeOf(c) == examTypeId && c.GetProperty("amount").GetDecimal() == 400m);
        Assert.All(charges, c => Assert.Equal(academicYear, c.GetProperty("academicYear").GetString()));

        // Every generated charge points at a charge type that exists.
        var typeIds = await _host.WithDbAsync(db => db.ChargeTypes.Select(t => t.Id).ToListAsync());
        Assert.All(charges, c => Assert.Contains(TypeOf(c), typeIds));

        var payment = await admin.PostAsJsonAsync("/api/payments", new
        {
            studentId, amountReceived = 1750m, concessionGiven = 0m, mode = "Cash", remarks = "first fee", receivedBy = adminName,
        });
        await AssertStatusAsync(payment, HttpStatusCode.Created);
        var receipt = await ReadJsonAsync(payment);
        Assert.Equal("PSS-00001", receipt.GetProperty("receiptNo").GetString());
        Assert.Equal(1750m, receipt.GetProperty("allocations").EnumerateArray().Sum(a => a.GetProperty("amountApplied").GetDecimal()));

        var status = await ReadJsonAsync(await admin.GetAsync($"/api/students/{studentId}/fee-status"));
        Assert.Equal(1750m, status.GetProperty("totalPaid").GetDecimal());

        // The new Admin sees only their own school.
        var schools = await ReadJsonAsync(await admin.GetAsync("/api/schools"));
        Assert.Equal(schoolId, Assert.Single(schools.EnumerateArray()).GetProperty("id").GetString());
    }
}
