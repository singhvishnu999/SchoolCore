namespace SchoolFeeBackend.Entities;

public class ChargeType
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = default!;
    public bool IsRecurringMonthly { get; set; }
}
