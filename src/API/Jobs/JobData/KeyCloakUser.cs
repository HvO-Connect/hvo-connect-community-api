using System.Text.Json.Serialization;
using HVO.Domain;

namespace API.Jobs.JobData;

internal class KeyCloakUser
{
    [JsonPropertyName("id")] public string id { get; set; }

    [JsonPropertyName("username")] public string username { get; set; }

    [JsonPropertyName("firstName")] public string firstName { get; set; }

    [JsonPropertyName("lastName")] public string lastName { get; set; }

    [JsonPropertyName("email")] public string email { get; set; }

    [JsonPropertyName("emailVerified")] public bool? emailVerified { get; set; }

    [JsonPropertyName("createdTimestamp")] public long? createdTimestamp { get; set; }

    [JsonPropertyName("enabled")] public bool? enabled { get; set; }

    [JsonPropertyName("totp")] public bool? totp { get; set; }

    [JsonPropertyName("disableableCredentialTypes")]
    public List<object> disableableCredentialTypes { get; set; }

    [JsonPropertyName("requiredActions")] public List<object> requiredActions { get; set; }

    [JsonPropertyName("notBefore")] public int? notBefore { get; set; }

    [JsonPropertyName("access")] public Access access { get; set; }
    [JsonPropertyName("attributes")] public KeyCloakUserAttributes? attributes { get; set; }

}
