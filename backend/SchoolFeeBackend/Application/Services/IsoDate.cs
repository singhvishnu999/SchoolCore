using System.Globalization;

namespace SchoolFeeBackend.Application.Services;

/// <summary>
/// Business dates travel through the API as "yyyy-MM-dd" (what System.Text.Json writes for DateOnly and what the
/// browser's date input produces). Request fields that carry a date are parsed strictly, culture-independently.
/// </summary>
public static class IsoDate
{
    public const string Format = "yyyy-MM-dd";

    public static bool TryParse(string? value, out DateOnly date)
        => DateOnly.TryParseExact(value?.Trim(), Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    public static string ToText(DateOnly date) => date.ToString(Format, CultureInfo.InvariantCulture);

    public static string? ToText(DateOnly? date) => date.HasValue ? ToText(date.Value) : null;

    /// <summary>"yyyy-MM", the month key used for grouping and for generated charge descriptions.</summary>
    public static string MonthKey(DateOnly date) => date.ToString("yyyy-MM", CultureInfo.InvariantCulture);
}
