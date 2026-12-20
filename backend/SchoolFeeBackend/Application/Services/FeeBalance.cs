using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Application.Services;

// A student's charges for the whole academic year are generated up front, so reporting (fee status, dashboard,
// defaulters) must only count charges that have already fallen due. Payments may still be taken in advance and are
// allocated against all outstanding charges, including upcoming ones (see PaymentService).
public static class FeeBalance
{
    // Same clock as Payment.PaymentDate: the IST calendar date. Services use their injected SchoolClock; this is the
    // production clock for callers without one.
    public static DateOnly Today() => SchoolClock.System.Today;

    public static bool IsDueBy(DateOnly dueDate, DateOnly today) => dueDate <= today;

    // Due = amount of charges due to date; Balance = what is still unpaid on those charges, settled charge by charge
    // (never negative per charge), so advance payments allocated to upcoming charges neither hide arrears nor push
    // the balance below zero. appliedByCharge = active (non-voided) allocations per charge id.
    public static (decimal Due, decimal Balance) DueToDate(IEnumerable<StudentCharge> charges, IReadOnlyDictionary<string, decimal> appliedByCharge, DateOnly today)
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
