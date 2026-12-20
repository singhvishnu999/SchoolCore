using SchoolFeeBackend.Application.Services;

namespace SchoolFeeBackend.Tests.Unit;

public class StudentDatesTests
{
    [Theory]
    [InlineData("2015-03-04", 2015, 3, 4)]
    [InlineData("2015-3-4", 2015, 3, 4)]
    [InlineData("2015-03-04T10:30:00Z", 2015, 3, 4)]
    [InlineData("2015-03-04 00:00:00", 2015, 3, 4)]
    [InlineData("2015/03/04", 2015, 3, 4)]
    [InlineData("2015.03.04", 2015, 3, 4)]
    [InlineData("04-03-2015", 2015, 3, 4)]
    [InlineData("04/03/2015", 2015, 3, 4)]
    [InlineData("04.03.2015", 2015, 3, 4)]
    [InlineData("04|03|2015", 2015, 3, 4)]
    [InlineData("4/3/2015", 2015, 3, 4)]
    [InlineData(" 28|02|2022 ", 2022, 2, 28)]
    [InlineData("29/02/2016", 2016, 2, 29)]
    public void Lenient_parse_reads_the_spreadsheet_and_legacy_formats(string text, int year, int month, int day)
    {
        Assert.True(StudentDates.TryParseLenient(text, out var date));
        Assert.Equal(new DateOnly(year, month, day), date);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("31/09/2021")]   // no 31 September
    [InlineData("29/02/2015")]   // not a leap year
    [InlineData("13/13/2015")]
    [InlineData("2015-02-30")]
    [InlineData("03|12|0222")]   // year typo
    [InlineData("01/01/2101")]
    [InlineData("42068")]        // an Excel serial number without a date format
    [InlineData("March 4 2015")]
    [InlineData("04-03-15")]     // two-digit year is ambiguous
    [InlineData("2015-03-04x")]
    public void Lenient_parse_rejects_everything_else(string? text)
    {
        Assert.False(StudentDates.TryParseLenient(text, out _));
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("", "  ", null)]
    [InlineData("2027-01-09", "2027-06-01", null)]   // today; an admission date may be ahead
    [InlineData("2027-01-10", null, "dob")]         // tomorrow
    [InlineData("09/01/2020", null, "dob")]         // the API only takes yyyy-MM-dd
    [InlineData("1899-12-31", null, "dob")]
    [InlineData(null, "2026-02-30", "admissionDate")]
    [InlineData(null, "01-06-2026", "admissionDate")]
    public void Api_validation(string? dob, string? admissionDate, string? errorField)
    {
        var error = StudentDates.Validate(dob, admissionDate, new DateOnly(2027, 1, 9));
        Assert.Equal(errorField, error?.Field);
    }
}
