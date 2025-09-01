using System.Text.Json.Serialization;

namespace API.Jobs.JobData;

public class KeyCloakUserAttributes
{
    [JsonPropertyName("group_roles")] public ICollection<string>? GroupRoles { get; set; }
    [JsonPropertyName("groups")] public ICollection<KeyCloakUserGroup>? Groups { get; set; }
}
