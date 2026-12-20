using SchoolFeeBackend.Application.Services;

namespace SchoolFeeBackend.Tests.Unit;

public class AcademicYearsTests
{
    [Theory]
    [InlineData("2026-27")]
    [InlineData("2026-2027")]
    [InlineData(" 2026-27 ")]
    public void Both_spellings_of_a_year_have_the_same_variants(string text)
        => Assert.Equal(new[] { "2026-27", "2026-2027" }, AcademicYears.Variants(text));

    [Fact]
    public void Century_rollover_is_handled()
        => Assert.Equal(new[] { "2099-00", "2099-2100" }, AcademicYears.Variants("2099-2100"));

    [Theory]
    [InlineData("2026-28")]
    [InlineData("2026-2028")]
    [InlineData("abc")]
    [InlineData("")]
    public void Text_that_is_not_a_year_pair_only_matches_itself(string text)
        => Assert.Equal(new[] { text.Trim() }, AcademicYears.Variants(text));

    [Fact]
    public void AreSame_compares_spellings()
    {
        Assert.True(AcademicYears.AreSame("2026-27", "2026-2027"));
        Assert.False(AcademicYears.AreSame("2026-27", "2027-28"));
    }
}
