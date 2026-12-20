using System.Globalization;
using System.Text.RegularExpressions;

namespace SchoolFeeBackend.Application.Services;

/// <summary>
/// Student date of birth and admission date. The API only accepts "yyyy-MM-dd" (<see cref="IsoDate"/>); spreadsheets
/// (the student import) and the legacy text columns use the formats read by <see cref="TryParseLenient"/>, the same
/// rules as the SQL conversion in migration StudentDateColumnsAndAuditRecordIndex.
/// </summary>
public static class StudentDates
{
    /// <summary>Plausible years for a date of birth or an admission date; anything else is a typo.</summary>
    public const int MinYear = 1900;
    public const int MaxYear = 2100;

    public const string AcceptedFormats = "dd-MM-yyyy, dd/MM/yyyy, dd.MM.yyyy or yyyy-MM-dd";

    // Year first: yyyy-MM-dd (optionally followed by a time, which is dropped), yyyy/MM/dd, yyyy.MM.dd.
    private static readonly Regex IsoLike = new(@"^(\d{4})-(\d{1,2})-(\d{1,2})(?:[T ].*)?$", RegexOptions.CultureInvariant);
    private static readonly Regex YearFirst = new(@"^(\d{4})[/.](\d{1,2})[/.](\d{1,2})$", RegexOptions.CultureInvariant);
    // Day first, as dates are written in India: dd-MM-yyyy, dd/MM/yyyy, dd.MM.yyyy, dd|MM|yyyy (also d-M-yyyy ...).
    private static readonly Regex DayFirst = new(@"^(\d{1,2})[-/.|](\d{1,2})[-/.|](\d{4})$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Reads a date typed by a person or stored by an older version: ISO yyyy-MM-dd (optionally with a time),
    /// yyyy/MM/dd, yyyy.MM.dd, or day first dd-MM-yyyy, dd/MM/yyyy, dd.MM.yyyy, dd|MM|yyyy (one-digit day/month too).
    /// False for anything else, for impossible dates (31/02/2020, 13/13/2020) and for years outside 1900-2100.
    /// </summary>
    public static bool TryParseLenient(string? text, out DateOnly date)
    {
        date = default;
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value)) return false;

        int year, month, day;
        var match = IsoLike.Match(value);
        if (!match.Success) match = YearFirst.Match(value);
        if (match.Success)
        {
            year = Number(match.Groups[1].Value);
            month = Number(match.Groups[2].Value);
            day = Number(match.Groups[3].Value);
        }
        else
        {
            match = DayFirst.Match(value);
            if (!match.Success) return false;
            day = Number(match.Groups[1].Value);
            month = Number(match.Groups[2].Value);
            year = Number(match.Groups[3].Value);
        }

        if (year is < MinYear or > MaxYear || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        date = new DateOnly(year, month, day);
        return true;
    }

    private static int Number(string digits) => int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);

    /// <summary>
    /// Null when the API request's dates are acceptable, otherwise the JSON field and its error: both are optional
    /// (blank = none), must be yyyy-MM-dd calendar dates within 1900-2100, and the date of birth cannot be after today.
    /// </summary>
    public static (string Field, string Error)? Validate(string? dob, string? admissionDate, DateOnly today)
    {
        if (!TryParseOptionalIso(dob, out var birth))
        {
            return ("dob", "Date of birth must be a valid date (yyyy-MM-dd).");
        }

        if (birth > today)
        {
            return ("dob", "Date of birth cannot be in the future.");
        }

        if (!TryParseOptionalIso(admissionDate, out _))
        {
            return ("admissionDate", "Admission date must be a valid date (yyyy-MM-dd).");
        }

        return null;
    }

    /// <summary>Blank -> null; otherwise a strict yyyy-MM-dd date (else an exception: callers validate first).</summary>
    public static DateOnly? ParseOptionalIso(string? value)
        => TryParseOptionalIso(value, out var date) ? date : throw new InvalidOperationException($"'{value}' is not a valid date (yyyy-MM-dd).");

    private static bool TryParseOptionalIso(string? value, out DateOnly? date)
    {
        date = null;
        if (string.IsNullOrWhiteSpace(value)) return true;
        if (!IsoDate.TryParse(value, out var parsed) || parsed.Year is < MinYear or > MaxYear) return false;
        date = parsed;
        return true;
    }
}
