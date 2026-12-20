using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Tests.Unit;

/// <summary>Default promotion order of classes and the next academic year's text.</summary>
public class AcademicYearRolloverOrderTests
{
    [Theory]
    [InlineData("2026-27", "2027-28")]
    [InlineData("2026-2027", "2027-2028")]
    [InlineData(" 2098-99 ", "2099-00")]
    [InlineData("2099-00", "2100-01")]
    public void Next_year_keeps_the_spelling(string current, string next) => Assert.Equal(next, AcademicYears.Next(current));

    [Theory]
    [InlineData("2026")]
    [InlineData("2026-28")]
    [InlineData("")]
    [InlineData(null)]
    public void Next_year_of_an_invalid_year_is_null(string? current) => Assert.Null(AcademicYears.Next(current));

    [Theory]
    [InlineData("Play Group", -4)]
    [InlineData("Pre-Nursery", -4)]
    [InlineData("Nursery", -3)]
    [InlineData("L.K.G.", -2)]
    [InlineData("LKG", -2)]
    [InlineData("UKG", -1)]
    [InlineData("Class 1", 1)]
    [InlineData("1st", 1)]
    [InlineData("Class 10", 10)]
    [InlineData("Std XII", 12)]
    [InlineData("Class IV", 4)]
    [InlineData("Toppers", int.MaxValue)]
    public void Class_names_have_a_level(string name, int level) => Assert.Equal(level, AcademicYearRolloverService.LevelOf(name));

    [Fact]
    public void Sort_order_comes_first_then_the_name_level()
    {
        ClassRoom Class(string id, string name, int sortOrder) => new() { Id = id, SchoolId = "s", Name = name, SortOrder = sortOrder };
        var classes = new[]
        {
            Class("c10", "Class 10", 1), Class("c2", "Class 2", 1), Class("ukg", "UKG", 1), Class("nur", "Nursery", 1),
            Class("c1", "Class 1", 1), Class("lkg", "LKG", 1), Class("special", "Remedial", 0),
        };

        var ordered = AcademicYearRolloverService.OrderClasses(classes);
        Assert.Equal(new[] { "special", "nur", "lkg", "ukg", "c1", "c2", "c10" }, ordered.Select(c => c.Id));

        var mapping = AcademicYearRolloverService.DefaultMapping(ordered);
        Assert.Equal("c2", mapping["c1"]);
        Assert.Equal("c10", mapping["c2"]);
        Assert.Null(mapping["c10"]);
    }
}
