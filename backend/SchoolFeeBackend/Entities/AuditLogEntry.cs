namespace SchoolFeeBackend.Entities;

public class AuditLogEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SchoolId { get; set; } = default!;
    public string TableName { get; set; } = default!;
    public string RecordId { get; set; } = default!;
    public string? Field { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public string ChangedBy { get; set; } = default!;
    public string ChangedAt { get; set; } = default!;
    public string? Reason { get; set; }
}
