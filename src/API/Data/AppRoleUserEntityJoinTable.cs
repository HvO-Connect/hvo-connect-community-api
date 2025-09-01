namespace API.Data;

public class AppRoleUserEntityJoinTable
{
    UserEntity User { get; set; }
    Guid EntityId { get; set; }
    ApplicationRole Role { get; set; }
    Guid RoleId { get; set; }
}