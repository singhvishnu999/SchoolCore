using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Application.Services;

// A student's charges for the whole academic year are generated up front, so reporting (fee status, dashboard,
// defaulters) must only count charges that have already fallen due. Payments may still be taken in advance and are
// allocated against all outstanding charges, including upcoming ones (see PaymentService).
public static class FeeBalance
{
    // Same clock as Payment.PaymentDate: the IST calendar date as yyyy-MM-dd, the format DueDate is stored in.
    // Services use their injected SchoolClock; this is the production clock for callers without one.
    public static string Today() => SchoolClock.System.TodayIso();

    // A missing or unreadable due date counts as due, so a malformed charge never silently drops out of arrears.
    public static bool IsDueBy(string? dueDate, string today)
    {
        if (string.IsNullOrWhiteSpace(dueDate)) return true;
        if (dueDate.Length >= 10 && dueDate[4] == '-' && dueDate[7] == '-')
        {
            return string.CompareOrdinal(dueDate, 0, today, 0, 10) <= 0;
        }

        return !DateTime.TryParse(dueDate, out var parsed) || string.CompareOrdinal(parsed.ToString("yyyy-MM-dd"), today) <= 0;
    }

    // Due = amount of charges due to date; Balance = what is still unpaid on those charges, settled charge by charge
    // (never negative per charge), so advance payments allocated to upcoming charges neither hide arrears nor push
    // the balance below zero. appliedByCharge = active (non-voided) allocations per charge id.
    public static (decimal Due, decimal Balance) DueToDate(IEnumerable<StudentCharge> charges, IReadOnlyDictionary<string, decimal> appliedByCharge, string today)
    {
        decimal due = 0, balance = 0;
        foreach (var charge in charges)
        {
            if (!IsDueBy(charge.DueDate, today)) continue;
            due += charge.Amount;
            balance += Math.Max(0, charge.Amount - appliedByCharge.GetValueOrDefault(charge.Id));
        }

        return (due, balance);
    }
}
