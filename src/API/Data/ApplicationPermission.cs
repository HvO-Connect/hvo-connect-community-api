using System.Text.Json.Serialization;

namespace API.Data;

public interface IPermission<T> : IPermission
{
    public Guid Id { get; set; }
    public string Identifier { get; set; }

    public T OwnerRole { get; set; }
    public Guid OwnerRoleId { get; set; }
}

public class ApplicationPermission : IPermission<ApplicationRole>
{
    public ApplicationPermission()
    {
    }

    public ApplicationPermission(string identifier)
    {
        Identifier = identifier;
    }

    public Guid Id { get; set; }
    public string Identifier { get; set; }

    [JsonIgnore]
    public ApplicationRole OwnerRole { get; set; }
    public Guid OwnerRoleId { get; set; }
}
