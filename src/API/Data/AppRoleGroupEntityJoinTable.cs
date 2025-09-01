namespace API.Data;

public class AppRoleGroupEntityJoinTable
{
    GroupEntity GroupEntity { get; set; }
    Guid EntityId { get; set; }
    ApplicationRole Role { get; set; }
    Guid RoleId { get; set; }
}