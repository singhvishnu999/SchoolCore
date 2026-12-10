namespace SchoolFeeBackend.Entities;

/// <summary>
/// The last receipt number issued by a school. Incremented atomically inside the payment transaction
/// (INSERT ... ON CONFLICT DO UPDATE ... RETURNING), so every school has its own gap-free receipt sequence.
/// </summary>
public class ReceiptCounter
{
    public string SchoolId { get; set; } = default!;
    public int LastNumber { get; set; }
}
