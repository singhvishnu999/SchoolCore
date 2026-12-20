using System.Text.RegularExpressions;

namespace SchoolFeeBackend.Application.Services;

/// <summary>
/// Rules for School.ReceiptPrefix. The default and collision rules are mirrored in SQL by migration
/// DateTypesMoneyPrecisionReceiptPrefix (backfill of existing schools); keep the two in step.
/// </summary>
public static class ReceiptPrefixes
{
    public const string Fallback = "SCH";
    public const int MaxLength = 6;

    private static readonly Regex Valid = new("^[A-Z0-9]{2,6}$", RegexOptions.CultureInvariant);

    /// <summary>Trimmed and upper-cased (input is accepted in any case).</summary>
    public static string Normalize(string? value) => (value ?? string.Empty).Trim().ToUpperInvariant();

    /// <summary>Null when the (normalized) prefix is 2-6 letters A-Z or digits, otherwise the error message.</summary>
    public static string? Validate(string? value)
        => Valid.IsMatch(Normalize(value)) ? null : "Receipt prefix must be 2 to 6 letters (A-Z) or digits, e.g. RPS.";

    /// <summary>
    /// Initials of the name's words (the first letter A-Z of each whitespace-separated word, upper-cased, at most 4),
    /// e.g. "Rohtas Public School" -> "RPS". A name giving fewer than 2 initials uses its first 3 letters instead
    /// ("Kendriya" -> "KEN"), and a name with fewer than 2 letters A-Z gets "SCH".
    /// </summary>
    public static string DefaultFor(string? schoolName)
    {
        var words = (schoolName ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var initials = new string(words
            .Select(word => word.FirstOrDefault(IsAsciiLetter))
            .Where(c => c != default)
            .Select(char.ToUpperInvariant)
            .Take(4)
            .ToArray());
        if (initials.Length >= 2) return initials;

        var letters = new string((schoolName ?? string.Empty).Where(IsAsciiLetter).Select(char.ToUpperInvariant).Take(3).ToArray());
        return letters.Length >= 2 ? letters : Fallback;
    }

    /// <summary>The prefix itself when free, else the first of prefix+"2", prefix+"3", ... (cut to fit 6 characters) that is free.</summary>
    public static string FirstFree(string prefix, IReadOnlySet<string> taken)
    {
        if (!taken.Contains(prefix)) return prefix;
        for (var n = 2; ; n++)
        {
            var suffix = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var candidate = prefix[..Math.Min(prefix.Length, MaxLength - suffix.Length)] + suffix;
            if (!taken.Contains(candidate)) return candidate;
        }
    }

    private static bool IsAsciiLetter(char c) => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z';
}
