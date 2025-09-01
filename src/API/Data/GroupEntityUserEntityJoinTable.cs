namespace API.Data;

public class GroupEntityUserEntityJoinTable
{
    UserEntity User { get; set; }
    Guid EntityId { get; set; }
    GroupEntity GroupEntity { get; set; }
    Guid GroupEntityId { get; set; }
}