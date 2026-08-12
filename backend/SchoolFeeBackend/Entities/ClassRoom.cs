namespace SchoolFeeBackend.Entities;

public class ClassRoom
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SchoolId { get; set; } = default!;
    public string Name { get; set; } = default!;
    public int SortOrder { get; set; }
}
