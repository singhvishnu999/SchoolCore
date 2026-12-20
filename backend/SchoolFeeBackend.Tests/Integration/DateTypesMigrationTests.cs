using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Tests.Infrastructure;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>
/// Migration DateTypesMoneyPrecisionReceiptPrefix on a database holding legacy data: text dates in the formats found in
/// the wild are converted, anything unconvertible aborts the migration with a clear message (nothing silently nulled),
/// and receipt prefixes/counters are backfilled. Each test uses its own throwaway database.
/// </summary>
public class DateTypesMigrationTests
{
    private const string PreviousMigration = "20261210160544_ConvertLegacyVarcharColumnsToText";
    private const string Migration = "20261210163157_DateTypesMoneyPrecisionReceiptPrefix";

    private static async Task WithLegacyDatabaseAsync(string legacySql, Func<SchoolFeeContext, Task> test)
    {
        var database = new TestDatabase();
        await database.CreateAsync();
        try
        {
            var options = new DbContextOptionsBuilder<SchoolFeeContext>().UseNpgsql(database.ConnectionString).Options;
            await using var db = new SchoolFeeContext(options, FixedTenantContext.AllSchools);
            await db.GetService<IMigrator>().MigrateAsync(PreviousMigration);
            await db.Database.ExecuteSqlRawAsync(legacySql);
            await test(db);
        }
        finally
        {
            await database.DropAsync();
        }
    }

    private static string School(string id, string name)
        => $"INSERT INTO \"Schools\" (\"Id\", \"Name\", \"AcademicYearStartMonth\", \"Status\", \"CurrentAcademicYear\") VALUES ('{id}', '{name.Replace("'", "''")}', 4, 'Active', '2026-27');";

    private static string Charge(string id, string? dueDate, string? date = null, string amount = "500", string schoolId = "s-a")
        => $"INSERT INTO \"StudentCharges\" (\"Id\", \"SchoolId\", \"StudentId\", \"ChargeTypeId\", \"ChargeTypeName\", \"Amount\", duedate, academicyear, status, date) " +
           $"VALUES ('{id}', '{schoolId}', 'stu', 'ct-tuition', 'Tuition', {amount}, {Literal(dueDate)}, '2026-27', 'Active', {Literal(date)});";

    private static string Payment(string id, string schoolId, string receiptNo, string paymentDate, string amount = "100")
        => $"INSERT INTO \"Payments\" (\"Id\", \"SchoolId\", \"StudentId\", \"StudentName\", \"AdmissionNo\", \"ClassName\", \"ReceiptNo\", \"PaymentDate\", \"AmountReceived\", \"ConcessionGiven\", \"Mode\", \"ReceivedBy\", \"Status\") " +
           $"VALUES ('{id}', '{schoolId}', 'stu', 'Student', 1, 'Class 1', '{receiptNo}', '{paymentDate}', {amount}, 0, 'Cash', 'staff', 'Active');";

    private static string Literal(string? value) => value is null ? "NULL" : $"'{value.Replace("'", "''")}'";

    [Fact]
    public async Task Legacy_text_dates_money_and_receipts_are_converted()
    {
        var legacy = string.Join("\n",
            School("s-a", "Rohtas Public School"),
            School("s-b", "Ram Public School"),    // same initials: gets RPS2
            School("s-c", "Kendriyavidyalaya"),
            School("s-d", "123"),
            School("s-e", "St. Xavier's High School"),
            Charge("c-iso", "2026-04-05", "2026-04-02"),
            Charge("c-short", "2026-4-5", ""),
            Charge("c-time", "2026-04-05T10:30:00Z"),
            Charge("c-space", " 2026-12-31 "),
            Charge("c-slash-ymd", "2026/12/31"),
            Charge("c-dmy-dash", "05-04-2026", "01/04/2026"),
            Charge("c-dmy-slash", "31/12/2026"),
            Charge("c-dmy-dot", "5.1.2027"),
            Charge("c-dmy-pipe", "28|02|2027"),
            Charge("c-leap", "2028-02-29", null, "0.01"),
            Payment("p-a1", "s-a", "RPS-00001", "2026-04-10"),
            Payment("p-a2", "s-a", "RPS-00007", "10/04/2026", "250.50"),
            Payment("p-b1", "s-b", "RPS-00003", "2026-04-11"),
            Payment("p-b2", "s-b", "MANUAL", "2026-04-12"));

        await WithLegacyDatabaseAsync(legacy, async db =>
        {
            await db.Database.MigrateAsync();

            var dueDates = await db.StudentCharges.AsNoTracking().ToDictionaryAsync(c => c.Id, c => (c.DueDate, c.Date));
            Assert.Equal((new DateOnly(2026, 4, 5), new DateOnly(2026, 4, 2)), dueDates["c-iso"]);
            Assert.Equal((new DateOnly(2026, 4, 5), (DateOnly?)null), dueDates["c-short"]); // blank optional date -> null
            Assert.Equal(new DateOnly(2026, 4, 5), dueDates["c-time"].DueDate);
            Assert.Equal(new DateOnly(2026, 12, 31), dueDates["c-space"].DueDate);
            Assert.Equal(new DateOnly(2026, 12, 31), dueDates["c-slash-ymd"].DueDate);
            Assert.Equal((new DateOnly(2026, 4, 5), new DateOnly(2026, 4, 1)), dueDates["c-dmy-dash"]); // day first
            Assert.Equal(new DateOnly(2026, 12, 31), dueDates["c-dmy-slash"].DueDate);
            Assert.Equal(new DateOnly(2027, 1, 5), dueDates["c-dmy-dot"].DueDate);
            Assert.Equal(new DateOnly(2027, 2, 28), dueDates["c-dmy-pipe"].DueDate);
            Assert.Equal(new DateOnly(2028, 2, 29), dueDates["c-leap"].DueDate);

            var payments = await db.Payments.AsNoTracking().ToDictionaryAsync(p => p.Id);
            Assert.Equal(new DateOnly(2026, 4, 10), payments["p-a1"].PaymentDate);
            Assert.Equal(new DateOnly(2026, 4, 10), payments["p-a2"].PaymentDate);
            Assert.Equal(250.50m, payments["p-a2"].AmountReceived);
            Assert.Equal("RPS-00007", payments["p-a2"].ReceiptNo); // receipt numbers are not changed

            var prefixes = await db.Schools.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.ReceiptPrefix);
            Assert.Equal("RPS", prefixes["s-a"]);
            Assert.Equal("RPS2", prefixes["s-b"]);
            Assert.Equal("KEN", prefixes["s-c"]);
            Assert.Equal("SCH", prefixes["s-d"]);
            Assert.Equal("SXHS", prefixes["s-e"]);
            // The SQL backfill and the application's default for new schools follow the same rules.
            Assert.Equal(ReceiptPrefixes.DefaultFor("Kendriyavidyalaya"), prefixes["s-c"]);
            Assert.Equal(ReceiptPrefixes.DefaultFor("St. Xavier's High School"), prefixes["s-e"]);
            Assert.Equal(ReceiptPrefixes.FirstFree(ReceiptPrefixes.DefaultFor("Ram Public School"), new HashSet<string> { "RPS" }), prefixes["s-b"]);

            // Counters continue after each school's highest existing numeric suffix (receipts used to be one global sequence).
            var counters = await db.ReceiptCounters.AsNoTracking().ToDictionaryAsync(c => c.SchoolId, c => c.LastNumber);
            Assert.Equal(7, counters["s-a"]);
            Assert.Equal(3, counters["s-b"]);
            Assert.Equal(0, counters["s-c"]);
            Assert.Equal(5, counters.Count);

            var columnTypes = await db.Database.SqlQueryRaw<string>(
                "SELECT table_name || '.' || column_name || ':' || data_type AS \"Value\" FROM information_schema.columns WHERE table_schema = 'public' AND column_name IN ('duedate', 'date', 'PaymentDate') ORDER BY 1").ToListAsync();
            Assert.Equal(new[] { "Payments.PaymentDate:date", "StudentCharges.date:date", "StudentCharges.duedate:date" }, columnTypes);
        });
    }

    [Theory]
    [InlineData("next week", null, "StudentCharges.duedate", "c-bad", "next week")]
    [InlineData("31/31/2026", null, "StudentCharges.duedate", "c-bad", "31/31/2026")]   // day-first but no such month
    [InlineData("2026-02-30", null, "StudentCharges.duedate", "c-bad", "2026-02-30")]   // no such day
    [InlineData("", null, "StudentCharges.duedate", "c-bad", "no value")]               // required
    [InlineData("2026-04-05", "April 1st", "StudentCharges.date", "c-bad", "April 1st")]
    public async Task Unconvertible_date_aborts_the_migration_with_a_clear_message(string dueDate, string? date, string column, string rowId, string detail)
    {
        await WithLegacyDatabaseAsync(School("s-a", "Rohtas Public School") + Charge("c-ok", "2026-04-05") + Charge(rowId, dueDate, date), async db =>
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.MigrateAsync());
            Assert.Contains(column, error.MessageText);
            Assert.Contains(rowId, error.MessageText);
            Assert.Contains(detail, error.MessageText);
            await AssertNotMigratedAsync(db);
        });
    }

    [Fact]
    public async Task Unconvertible_payment_date_aborts_the_migration()
    {
        await WithLegacyDatabaseAsync(School("s-a", "Rohtas Public School") + Payment("p-bad", "s-a", "RPS-00001", "yesterday"), async db =>
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.MigrateAsync());
            Assert.Contains("Payments.PaymentDate", error.MessageText);
            Assert.Contains("p-bad", error.MessageText);
            await AssertNotMigratedAsync(db);
        });
    }

    [Theory]
    [InlineData("100.005")]
    [InlineData("10000000000")]
    public async Task Money_that_does_not_fit_numeric_12_2_aborts_the_migration(string amount)
    {
        await WithLegacyDatabaseAsync(School("s-a", "Rohtas Public School") + Charge("c-money", "2026-04-05", null, amount), async db =>
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.MigrateAsync());
            Assert.Contains("numeric(12,2)", error.MessageText);
            Assert.Contains("StudentCharges.Amount", error.MessageText);
            Assert.Contains("c-money", error.MessageText);
            await AssertNotMigratedAsync(db);
        });
    }

    [Fact]
    public async Task Duplicate_receipt_numbers_in_a_school_abort_the_migration()
    {
        var legacy = School("s-a", "Rohtas Public School")
            + Payment("p-1", "s-a", "RPS-00004", "2026-04-10")
            + Payment("p-2", "s-a", "RPS-00004", "2026-04-11");
        await WithLegacyDatabaseAsync(legacy, async db =>
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.MigrateAsync());
            Assert.Contains("duplicate receipt numbers", error.MessageText);
            Assert.Contains("RPS-00004", error.MessageText);
            await AssertNotMigratedAsync(db);
        });
    }

    // The failed migration ran in one transaction: it is not recorded and the columns are still text.
    private static async Task AssertNotMigratedAsync(SchoolFeeContext db)
    {
        Assert.Equal(PreviousMigration, (await db.Database.GetAppliedMigrationsAsync()).Last());
        Assert.DoesNotContain(Migration, await db.Database.GetAppliedMigrationsAsync());
        var dueDateType = await db.Database.SqlQueryRaw<string>(
            "SELECT data_type AS \"Value\" FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'StudentCharges' AND column_name = 'duedate'").SingleAsync();
        Assert.Equal("text", dueDateType);
    }
}
