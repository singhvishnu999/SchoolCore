using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Application.Services;

/// <summary>
/// Charge types the application itself generates charges with (student admission, monthly tuition and transport) and
/// refers to by fixed id. They are not demo data: every database needs them, so startup creates any that are missing
/// (<see cref="Data.SeedData.EnsureBuiltInChargeTypes"/>), and they cannot be deleted.
/// </summary>
public static class BuiltInChargeTypes
{
    public const string TuitionId = "ct-tuition";
    public const string TransportId = "ct-transport";
    public const string AdmissionId = "ct-admission";

    /// <summary>Id, name and recurrence of each built-in type (the names match what charge generation writes).</summary>
    public static IReadOnlyList<ChargeType> All { get; } = new[]
    {
        new ChargeType { Id = TuitionId, Name = "Tuition", IsRecurringMonthly = true },
        new ChargeType { Id = TransportId, Name = "Transport", IsRecurringMonthly = true },
        new ChargeType { Id = AdmissionId, Name = "Admission Fee", IsRecurringMonthly = false },
    };

    public static bool IsBuiltIn(string? id) => All.Any(type => string.Equals(type.Id, id, StringComparison.Ordinal));
}
