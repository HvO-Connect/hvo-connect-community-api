namespace API.Data;

public class GroupRoleUserEntityJoinTable
{
    public UserEntity User { get; set; }
    public Guid EntityId { get; set; }
    public GroupRole Role { get; set; }
    public Guid RoleId { get; set; }
}
