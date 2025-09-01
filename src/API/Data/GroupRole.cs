namespace API.Data;

public class GroupRole : IRole<GroupPermission>
{
    public Group Group { get; set; }
    public Guid GroupId { get; set; }
    public Guid Id { get; set; }
    public string Name { get; set; }
    public ICollection<GroupPermission> Permissions { get; set; } = new List<GroupPermission>();
    public ICollection<UserEntity> RoleUserMembers { get; set; } = new List<UserEntity>();
    public ICollection<GroupEntity> RoleGroupMembers { get; set; } = new List<GroupEntity>();
    public ICollection<GroupRoleUserEntityJoinTable> GroupRoleUserEntityJoinTables { get; set; } = new List<GroupRoleUserEntityJoinTable>();
    public ICollection<GroupRoleGroupEntityJoinTable> GroupRoleGroupEntityJoinTables { get; set; } = new List<GroupRoleGroupEntityJoinTable>();
}
