namespace API.Data;

public interface IEntity : ITrackable
{
    public Guid Id { get; set; }
    public string AuthProviderUserId { get; set; }
    public string AuthProvider { get; set; }
    public string Name { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public ICollection<Group> OwnedGroups { get; set; }
    public IEnumerable<ApplicationRole> AppRoles { get; set; }
    public IEnumerable<GroupRole> GroupRoles { get; set; }
}
