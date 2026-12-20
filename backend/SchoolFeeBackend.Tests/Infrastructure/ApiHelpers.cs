using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace SchoolFeeBackend.Tests.Infrastructure;

public static class ApiHelpers
{
    // Seeded students use admission numbers 1001-1060; tests use their own range so they never collide.
    private static int _nextAdmissionNo = 700_000;

    public static int NextAdmissionNo() => Interlocked.Increment(ref _nextAdmissionNo);

    private static int _nextReceiptPrefix = 0;

    /// <summary>A receipt prefix no other test uses (schools' prefixes are unique): "T" + 5 digits.</summary>
    public static string UniqueReceiptPrefix() => $"T{Interlocked.Increment(ref _nextReceiptPrefix):D5}";

    /// <summary>Today's business date (IST, yyyy-MM-dd), the same clock the app uses when not frozen.</summary>
    public static string Today() => SchoolFeeBackend.Application.Services.IsoDate.ToText(SchoolFeeBackend.Application.Services.SchoolClock.System.Today);

    /// <summary>
    /// Creates a student in the seeded school via the API. Nursery has a fee structure (500/month), so the student
    /// gets 12 monthly tuition charges for the academic year plus any "All classes" charge rules.
    /// </summary>
    public static async Task<string> CreateStudentAsync(HttpClient client, string classId = "cls-nur", string className = "Nursery")
    {
        var admissionNo = NextAdmissionNo();
        var response = await client.PostAsJsonAsync("/api/students", StudentBody(admissionNo, classId, className));
        await AssertStatusAsync(response, HttpStatusCode.Created);
        var student = await ReadJsonAsync(response);
        return student.GetProperty("id").GetString()!;
    }

    public static object StudentBody(int admissionNo, string classId, string className) => new
    {
        admissionNo,
        name = $"Test Student {admissionNo}",
        classId,
        className,
        transportOpted = false,
        birthCertificateSubmitted = false,
        aadhaarSubmitted = false,
        fatherName = $"Test Father {admissionNo}",
        status = "Active",
    };

    public static async Task<JsonElement> AddChargeAsync(HttpClient client, string studentId, decimal amount, string dueDate)
    {
        var response = await client.PostAsJsonAsync($"/api/students/{studentId}/charges", new
        {
            chargeTypeId = "ct-books",
            chargeTypeName = "Books",
            description = $"Test charge due {dueDate}",
            amount,
            dueDate,
        });
        await AssertStatusAsync(response, HttpStatusCode.Created);
        return await ReadJsonAsync(response);
    }

    public static Task<HttpResponseMessage> PostPaymentAsync(HttpClient client, string studentId, decimal amount, decimal concession = 0)
        => client.PostAsJsonAsync("/api/payments", new
        {
            studentId,
            amountReceived = amount,
            concessionGiven = concession,
            mode = "Cash",
            remarks = "integration test",
            receivedBy = "spoofed-name",
        });

    public static async Task<JsonElement> CreatePaymentAsync(HttpClient client, string studentId, decimal amount, decimal concession = 0)
    {
        var response = await PostPaymentAsync(client, studentId, amount, concession);
        await AssertStatusAsync(response, HttpStatusCode.Created);
        return await ReadJsonAsync(response);
    }

    public static async Task<FeeStatus> GetFeeStatusAsync(HttpClient client, string studentId)
    {
        var response = await client.GetAsync($"/api/students/{studentId}/fee-status");
        await AssertStatusAsync(response, HttpStatusCode.OK);
        var json = await ReadJsonAsync(response);
        return new FeeStatus(json.GetProperty("totalDue").GetDecimal(), json.GetProperty("totalPaid").GetDecimal(), json.GetProperty("balance").GetDecimal());
    }

    public static async Task<Ledger> GetLedgerAsync(HttpClient client, string studentId)
    {
        var response = await client.GetAsync($"/api/students/{studentId}/ledger");
        await AssertStatusAsync(response, HttpStatusCode.OK);
        var json = await ReadJsonAsync(response);
        var charges = json.GetProperty("charges").EnumerateArray()
            .Select(c => new LedgerCharge(c.GetProperty("id").GetString()!, c.GetProperty("amount").GetDecimal(), c.GetProperty("dueDate").GetString()!, c.GetProperty("status").GetString()!))
            .ToList();
        var payments = json.GetProperty("payments").EnumerateArray()
            .Select(p => new LedgerPayment(
                p.GetProperty("id").GetString()!,
                p.GetProperty("status").GetString()!,
                p.GetProperty("allocations").EnumerateArray()
                    .Select(a => (ChargeId: a.GetProperty("studentChargeId").GetString()!, Amount: a.GetProperty("amountApplied").GetDecimal()))
                    .ToList()))
            .ToList();
        return new Ledger(charges, payments);
    }

    public static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    public static async Task AssertStatusAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        if (response.StatusCode != expected)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.Fail($"Expected {(int)expected} {expected} from {response.RequestMessage?.Method} {response.RequestMessage?.RequestUri?.PathAndQuery} but got {(int)response.StatusCode} {response.StatusCode}: {body}");
        }
    }
}

public sealed record FeeStatus(decimal TotalDue, decimal TotalPaid, decimal Balance);

public sealed record LedgerCharge(string Id, decimal Amount, string DueDate, string Status);

public sealed record LedgerPayment(string Id, string Status, List<(string ChargeId, decimal Amount)> Allocations);

public sealed record Ledger(List<LedgerCharge> Charges, List<LedgerPayment> Payments)
{
    public IEnumerable<LedgerCharge> ActiveCharges => Charges.Where(c => c.Status == "Active");

    public Dictionary<string, decimal> AppliedByCharge() => Payments
        .Where(p => p.Status == "Active")
        .SelectMany(p => p.Allocations)
        .GroupBy(a => a.ChargeId)
        .ToDictionary(g => g.Key, g => g.Sum(a => a.Amount));

    /// <summary>Unpaid amount over every active charge, including ones not yet due (what a payment may settle).</summary>
    public decimal TotalOutstanding()
    {
        var applied = AppliedByCharge();
        return ActiveCharges.Sum(c => Math.Max(0, c.Amount - applied.GetValueOrDefault(c.Id)));
    }
}

public static class StudentChargeTestExtensions
{
    /// <summary>The charge's due date as the API writes it (yyyy-MM-dd).</summary>
    public static string Due(this SchoolFeeBackend.Entities.StudentCharge charge) => SchoolFeeBackend.Application.Services.IsoDate.ToText(charge.DueDate);
}
