using System.Text.Json.Serialization;

namespace HVO.Domain;

public class Access
{
    [JsonPropertyName("manageGroupMembership")]
    public bool? manageGroupMembership { get; set; }

    [JsonPropertyName("view")] public bool? view { get; set; }

    [JsonPropertyName("mapRoles")] public bool? mapRoles { get; set; }

    [JsonPropertyName("impersonate")] public bool? impersonate { get; set; }

    [JsonPropertyName("manage")] public bool? manage { get; set; }
}
