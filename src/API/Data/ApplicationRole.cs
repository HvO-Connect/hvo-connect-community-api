namespace API.Data;

public class ApplicationRole : IRole<ApplicationPermission>
{
    public Guid Id { get; set; }
    public string Name { get; set; }
    public ICollection<ApplicationPermission> Permissions { get; set; } = new List<ApplicationPermission>();
    public ICollection<UserEntity> RoleUserMembers { get; set; } = new List<UserEntity>();
    public ICollection<GroupEntity> RoleGroupMembers { get; set; } = new List<GroupEntity>();
    public ICollection<AppRoleUserEntityJoinTable> ApplicationRoleUserEntityJoinTables { get; set; } = new List<AppRoleUserEntityJoinTable>();
}
