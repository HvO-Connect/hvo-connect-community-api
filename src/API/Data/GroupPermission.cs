namespace API.Data;

public class GroupPermission : IPermission<GroupRole>
{
    public GroupPermission()
    {
    }

    public GroupPermission(string identifier)
    {
        Identifier = identifier;
    }

    public Guid Id { get; set; }
    public string Identifier { get; set; }

    public GroupRole OwnerRole { get; set; }
    public Guid OwnerRoleId { get; set; }
}