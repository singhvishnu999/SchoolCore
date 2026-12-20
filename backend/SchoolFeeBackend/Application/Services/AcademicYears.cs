using System.Globalization;
using System.Text.RegularExpressions;

namespace SchoolFeeBackend.Application.Services;

/// <summary>
/// Academic-year text. Both "2026-27" and "2026-2027" are accepted for a school (ReferenceService.ValidateAcademicYear)
/// and stored as typed, so a charge rule written one way must still match a school whose year is written the other way.
/// </summary>
public static class AcademicYears
{
    private static readonly Regex Pattern = new(@"^(\d{4})-(\d{2}|\d{4})$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Every spelling of the same academic year: ["2026-27", "2026-2027"] for either of them. Text that is not a valid
    /// "YYYY-YY"/"YYYY-YYYY" pair of consecutive years is returned as is (trimmed), so it still matches itself exactly.
    /// </summary>
    public static IReadOnlyList<string> Variants(string? text)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        var match = Pattern.Match(trimmed);
        if (!match.Success)
        {
            return new[] { trimmed };
        }

        var start = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var end = match.Groups[2].Value;
        var shortForm = $"{start.ToString(CultureInfo.InvariantCulture)}-{((start + 1) % 100).ToString("00", CultureInfo.InvariantCulture)}";
        var longForm = $"{start.ToString(CultureInfo.InvariantCulture)}-{(start + 1).ToString(CultureInfo.InvariantCulture)}";
        return end == shortForm[5..] || end == longForm[5..] ? new[] { shortForm, longForm } : new[] { trimmed };
    }

    /// <summary>True when both texts name the same academic year (in either spelling).</summary>
    public static bool AreSame(string? a, string? b) => Variants(a).Intersect(Variants(b), StringComparer.Ordinal).Any();

    /// <summary>
    /// The first calendar year of a valid "YYYY-YY"/"YYYY-YYYY" academic year (2026 for "2026-27"), or null when the text
    /// is not one.
    /// </summary>
    public static int? StartYear(string? text)
    {
        var variants = Variants(text);
        return variants.Count == 2 ? int.Parse(variants[0][..4], CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// The academic year after <paramref name="text"/>, written the same way ("2026-27" -> "2027-28",
    /// "2026-2027" -> "2027-2028"), or null when the text is not a valid academic year.
    /// </summary>
    public static string? Next(string? text)
    {
        if (StartYear(text) is not { } start) return null;
        var next = start + 1;
        var longForm = text!.Trim().Length == 9;
        return longForm
            ? $"{next.ToString(CultureInfo.InvariantCulture)}-{(next + 1).ToString(CultureInfo.InvariantCulture)}"
            : $"{next.ToString(CultureInfo.InvariantCulture)}-{((next + 1) % 100).ToString("00", CultureInfo.InvariantCulture)}";
    }
}
