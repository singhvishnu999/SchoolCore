using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Tests.Infrastructure;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>
/// Migration StudentDateColumnsAndAuditRecordIndex on a database holding legacy student dates: text in the formats found
/// in the wild is converted, blanks become null, and anything unconvertible aborts the migration listing every offending
/// value (nothing silently nulled, nothing half-migrated). Each test uses its own throwaway database.
/// </summary>
public class StudentDateMigrationTests
{
    private const string PreviousMigration = "20261210163157_DateTypesMoneyPrecisionReceiptPrefix";
    private const string Migration = "20261210172203_StudentDateColumnsAndAuditRecordIndex";

    private static async Task WithLegacyDatabaseAsync(string legacySql, Func<SchoolFeeContext, Task> test)
    {
        var database = new TestDatabase();
        await database.CreateAsync();
        try
        {
            var options = new DbContextOptionsBuilder<SchoolFeeContext>().UseNpgsql(database.ConnectionString).Options;
            await using var db = new SchoolFeeContext(options, FixedTenantContext.AllSchools);
            await db.GetService<IMigrator>().MigrateAsync(PreviousMigration);
            await db.Database.ExecuteSqlRawAsync(SchoolAndClass + legacySql);
            await test(db);
        }
        finally
        {
            await database.DropAsync();
        }
    }

    private const string SchoolAndClass =
        "INSERT INTO \"Schools\" (\"Id\", \"Name\", \"AcademicYearStartMonth\", \"Status\", \"CurrentAcademicYear\", \"ReceiptPrefix\") VALUES ('s-a', 'Rohtas Public School', 4, 'Active', '2026-27', 'RPS');" +
        "INSERT INTO \"ClassRooms\" (\"Id\", \"SchoolId\", \"Name\", \"SortOrder\") VALUES ('cls-1', 's-a', 'Class 1', 1);";

    private static int _admissionNo;

    private static string Student(string id, string? dob, string? admissionDate = null)
        => $"INSERT INTO \"Students\" (\"Id\", \"SchoolId\", \"AdmissionNo\", \"Name\", \"ClassId\", \"ClassName\", \"TransportOpted\", \"BirthCertificateSubmitted\", \"AadhaarSubmitted\", \"Status\", \"Dob\", \"AdmissionDate\") " +
           $"VALUES ('{id}', 's-a', {Interlocked.Increment(ref _admissionNo)}, 'Student {id}', 'cls-1', 'Class 1', false, false, false, 'Active', {Literal(dob)}, {Literal(admissionDate)});";

    private static string Literal(string? value) => value is null ? "NULL" : $"'{value.Replace("'", "''")}'";

    [Fact]
    public async Task Legacy_text_dates_are_converted()
    {
        var legacy = string.Join("\n",
            Student("st-pipe", "28|02|2022", "2026-04-01"),
            Student("st-pipe-short", "3|7|2019"),
            Student("st-iso", "2015-03-04", "2026-04-05T10:30:00Z"),
            Student("st-iso-short", "2015-3-4"),
            Student("st-iso-space", " 2015-03-04 00:00:00 "),
            Student("st-ymd-slash", "2015/03/04"),
            Student("st-dmy-dash", "04-03-2015", "01/06/2026"),
            Student("st-dmy-slash", "31/12/2014"),
            Student("st-dmy-dot", "5.1.2016"),
            Student("st-leap", "29|02|2016"),
            Student("st-blank", "", "   "),
            Student("st-null", null, null));

        await WithLegacyDatabaseAsync(legacy, async db =>
        {
            await db.Database.MigrateAsync();

            var dates = await db.Students.AsNoTracking().ToDictionaryAsync(s => s.Id, s => (s.Dob, s.AdmissionDate));
            Assert.Equal((new DateOnly(2022, 2, 28), new DateOnly(2026, 4, 1)), dates["st-pipe"]);
            Assert.Equal(new DateOnly(2019, 7, 3), dates["st-pipe-short"].Dob);
            Assert.Equal((new DateOnly(2015, 3, 4), new DateOnly(2026, 4, 5)), dates["st-iso"]);
            Assert.Equal(new DateOnly(2015, 3, 4), dates["st-iso-short"].Dob);
            Assert.Equal(new DateOnly(2015, 3, 4), dates["st-iso-space"].Dob);
            Assert.Equal(new DateOnly(2015, 3, 4), dates["st-ymd-slash"].Dob);
            Assert.Equal((new DateOnly(2015, 3, 4), new DateOnly(2026, 6, 1)), dates["st-dmy-dash"]); // day first
            Assert.Equal(new DateOnly(2014, 12, 31), dates["st-dmy-slash"].Dob);
            Assert.Equal(new DateOnly(2016, 1, 5), dates["st-dmy-dot"].Dob);
            Assert.Equal(new DateOnly(2016, 2, 29), dates["st-leap"].Dob);
            Assert.Equal(((DateOnly?)null, (DateOnly?)null), dates["st-blank"]);
            Assert.Equal(((DateOnly?)null, (DateOnly?)null), dates["st-null"]);

            var columnTypes = await db.Database.SqlQueryRaw<string>(
                "SELECT column_name || ':' || data_type AS \"Value\" FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'Students' AND column_name IN ('Dob', 'AdmissionDate') ORDER BY 1").ToListAsync();
            Assert.Equal(new[] { "AdmissionDate:date", "Dob:date" }, columnTypes);

            // The temporary parse function is gone.
            Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM pg_proc WHERE proname = 'schoolfee_parse_student_date'").SingleAsync());
        });
    }

    [Theory]
    [InlineData("Dob", "31|09|2021", "not a valid calendar date")]
    [InlineData("Dob", "13/13/2015", "not a valid calendar date")]
    [InlineData("Dob", "03|12|0222", "year outside 1900-2100")]
    [InlineData("Dob", "March 4th 2015", "not a date in a known format")]
    [InlineData("Dob", "2015-02-30", "not a valid calendar date")]
    [InlineData("AdmissionDate", "next week", "not a date in a known format")]
    public async Task Unconvertible_date_aborts_the_migration_with_a_clear_message(string column, string value, string reason)
    {
        var bad = column == "Dob" ? Student("st-bad", value) : Student("st-bad", "2015-03-04", value);
        await WithLegacyDatabaseAsync(Student("st-ok", "28|02|2022") + bad, async db =>
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.MigrateAsync());
            Assert.Contains($"Students.{column}", error.MessageText);
            Assert.Contains("st-bad", error.MessageText);
            Assert.Contains(value, error.MessageText);
            Assert.Contains(reason, error.MessageText);
            Assert.DoesNotContain("st-ok", error.MessageText);
            await AssertNotMigratedAsync(db);
        });
    }

    [Fact]
    public async Task Every_unconvertible_value_is_listed_at_once()
    {
        var legacy = Student("st-a", "31|09|2021") + Student("st-b", "03|12|0222") + Student("st-c", "2015-03-04", "soon") + Student("st-ok", "01|01|2020");
        await WithLegacyDatabaseAsync(legacy, async db =>
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.MigrateAsync());
            Assert.Contains("3 value(s)", error.MessageText);
            Assert.Contains("st-a", error.MessageText);
            Assert.Contains("st-b", error.MessageText);
            Assert.Contains("Students.AdmissionDate: student st-c", error.MessageText);
            await AssertNotMigratedAsync(db);

            // Once corrected, the migration runs.
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Students\" SET \"Dob\" = '30|09|2021' WHERE \"Id\" = 'st-a'; UPDATE \"Students\" SET \"Dob\" = '03|12|2022' WHERE \"Id\" = 'st-b'; UPDATE \"Students\" SET \"AdmissionDate\" = NULL WHERE \"Id\" = 'st-c';");
            await db.Database.MigrateAsync();
            Assert.Equal(new DateOnly(2022, 12, 3), await db.Students.Where(s => s.Id == "st-b").Select(s => s.Dob).SingleAsync());
        });
    }

    [Fact]
    public async Task Down_restores_text_columns_in_yyyy_MM_dd()
    {
        await WithLegacyDatabaseAsync(Student("st-pipe", "28|02|2022", "01/04/2026"), async db =>
        {
            await db.Database.MigrateAsync();
            await db.GetService<IMigrator>().MigrateAsync(PreviousMigration);
            var values = await db.Database.SqlQueryRaw<string>("SELECT \"Dob\" || ' ' || \"AdmissionDate\" AS \"Value\" FROM \"Students\"").SingleAsync();
            Assert.Equal("2022-02-28 2026-04-01", values);
        });
    }

    // The failed migration ran in one transaction: it is not recorded and the columns are still text with their values.
    private static async Task AssertNotMigratedAsync(SchoolFeeContext db)
    {
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();
        Assert.Equal(PreviousMigration, applied.Last());
        Assert.DoesNotContain(Migration, applied);
        var types = await db.Database.SqlQueryRaw<string>(
            "SELECT data_type AS \"Value\" FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'Students' AND column_name IN ('Dob', 'AdmissionDate')").ToListAsync();
        Assert.Equal(new[] { "text", "text" }, types);
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM pg_proc WHERE proname = 'schoolfee_parse_student_date'").SingleAsync());
    }
}
