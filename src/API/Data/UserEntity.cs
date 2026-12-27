namespace API.Data;

public class UserEntity : IEntity
{
    public string? Email { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public List<string> HiorgGroupNames { get; set; } = new();
    public List<string> HiOrgPermissions { get; set; } = new();
    public ICollection<GroupEntity> MemberOfGroupEntities { get; set; } = new List<GroupEntity>();

    public Guid Id { get; set; }
    public string AuthProviderUserId { get; set; }
    public string AuthProvider { get; set; }
    public string Name { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    // True if the login server no longer has this user. The user is then hidden from all queries.
    // The flag is reset when the user is found again.
    public bool IsNotListedInAuthProviderAnymore { get; set; }
    public ICollection<Group> OwnedGroups { get; set; }
    public IEnumerable<ApplicationRole> AppRoles { get; set; }
    public IEnumerable<GroupRole> GroupRoles { get; set; }
    public ICollection<GroupRoleUserEntityJoinTable> GroupRoleUserEntityJoinTables { get; set; } = new List<GroupRoleUserEntityJoinTable>();
    public ICollection<GroupRoleGroupEntityJoinTable> GroupRoleGroupEntityJoinTables { get; set; } = new List<GroupRoleGroupEntityJoinTable>();
    public ICollection<AppRoleUserEntityJoinTable> ApplicationRoleUserEntityJoinTables { get; set; } = new List<AppRoleUserEntityJoinTable>();
}

