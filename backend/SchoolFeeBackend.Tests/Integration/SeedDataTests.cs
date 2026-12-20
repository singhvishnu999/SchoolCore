using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Data;
using SchoolFeeBackend.Tests.Infrastructure;

namespace SchoolFeeBackend.Tests.Integration;

/// <summary>The Development demo seed, run on its own throwaway database at a chosen business date.</summary>
public class SeedDataTests
{
    [Theory]
    [InlineData(2026, 12, 10)]
    [InlineData(2027, 6, 15)]
    [InlineData(2028, 4, 2)]
    public async Task Seeded_charges_and_payments_belong_to_the_seeded_academic_year(int year, int month, int day)
    {
        var database = new TestDatabase();
        await database.CreateAsync();
        try
        {
            var options = new DbContextOptionsBuilder<SchoolFeeContext>().UseNpgsql(database.ConnectionString).Options;
            await using var db = new SchoolFeeContext(options);
            await db.Database.MigrateAsync();
            var now = new DateTimeOffset(year, month, day, 12, 0, 0, SchoolClock.IndiaOffset);

            // Seeding runs like startup: with no tenant at all (the filters hide everything), so it must not depend on them.
            SeedData.Initialize(db, new SchoolClock(() => now));
            Assert.False(await db.Students.AnyAsync());

            // Read the result back as trusted code that sees every school.
            await using var all = new SchoolFeeContext(options, FixedTenantContext.AllSchools);
            Assert.False(await all.AuditLogEntries.AnyAsync()); // demo data is never audited

            var school = await all.Schools.SingleAsync();
            var startYear = month >= 4 ? year : year - 1;
            Assert.Equal($"{startYear}-{(startYear + 1) % 100:00}", school.CurrentAcademicYear);
            var yearStart = new DateOnly(startYear, 4, 1);
            var yearEnd = new DateOnly(startYear + 1, 4, 1);
            var charges = await all.StudentCharges.AsNoTracking().ToListAsync();
            Assert.NotEmpty(charges);
            Assert.All(charges, c =>
            {
                Assert.Equal(school.CurrentAcademicYear, c.AcademicYear);
                Assert.True(c.DueDate >= yearStart && c.DueDate < yearEnd, $"{c.DueDate} outside {school.CurrentAcademicYear}");
            });
            var today = DateOnly.FromDateTime(now.DateTime);
            Assert.All(await all.Payments.AsNoTracking().ToListAsync(), p => Assert.True(p.PaymentDate <= today, $"payment dated {p.PaymentDate} after {today}"));

            // Seeded receipts use the school's prefix, and its counter continues after them.
            Assert.Equal("RPS", school.ReceiptPrefix);
            var receipts = await all.Payments.AsNoTracking().Select(p => p.ReceiptNo).ToListAsync();
            Assert.All(receipts, r => Assert.Matches(@"^RPS-\d{5}$", r));
            var counter = await all.ReceiptCounters.AsNoTracking().SingleAsync(c => c.SchoolId == school.Id);
            Assert.Equal(receipts.Count, counter.LastNumber);
        }
        finally
        {
            await database.DropAsync();
        }
    }
}
