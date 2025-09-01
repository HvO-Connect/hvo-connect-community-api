namespace API.Data;

public class GroupEntity : IEntity
{
    public ICollection<UserEntity> Members { get; set; } = new List<UserEntity>();
    public Guid Id { get; set; }
    public string AuthProviderUserId { get; set; }
    public string AuthProvider { get; set; }
    public string Name { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public ICollection<Group> OwnedGroups { get; set; }
    public IEnumerable<ApplicationRole> AppRoles { get; set; }
    public IEnumerable<GroupRole> GroupRoles { get; set; }
    public ICollection<GroupRoleUserEntityJoinTable> GroupRoleUserEntityJoinTables { get; set; } = new List<GroupRoleUserEntityJoinTable>();
    public ICollection<GroupRoleGroupEntityJoinTable> GroupRoleGroupEntityJoinTables { get; set; } = new List<GroupRoleGroupEntityJoinTable>();
    public ICollection<AppRoleUserEntityJoinTable> ApplicationRoleUserEntityJoinTables { get; set; } = new List<AppRoleUserEntityJoinTable>();
}
