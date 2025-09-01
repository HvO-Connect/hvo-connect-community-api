namespace API.Data;

public class GroupRoleGroupEntityJoinTable
{
    public GroupEntity GroupEntity { get; set; }
    public Guid EntityId { get; set; }
    public GroupRole Role { get; set; }
    public Guid RoleId { get; set; }
}
