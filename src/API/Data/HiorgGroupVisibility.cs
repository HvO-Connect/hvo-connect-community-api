namespace API.Data;

public class HiorgGroupVisibility : ITrackable
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool CannotSeeOtherGroups { get; set; }
    public bool CannotSeeOtherGroupsEvenWithAdvancedPermissions { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
