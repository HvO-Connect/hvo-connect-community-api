using System.Text.Json.Serialization;

namespace HVO.Domain;

public class ProtocolModel
{
    [JsonPropertyName("id")] public string Id { get; set; }
    [JsonPropertyName("version")] public int version { get; set; }
    [JsonPropertyName("templateName")] public string? templateName { get; set; }
    [JsonPropertyName("NameFieldOfProtocol")] public List<string>? NameFieldOfProtocol { get; set; }
    [JsonPropertyName("groupIds")] public ICollection<string>? groupIds { get; set; } = new List<string>();
    [JsonPropertyName("markAsDraft")] public bool? markAsDraft { get; set; }
    [JsonPropertyName("Schema")] public List<FilledSchema> Schema { get; set; }
    [JsonPropertyName("date")] public DateTime date { get; set; }
    [JsonPropertyName("State")] public ProtocolState State { get; set; }

}

public enum ProtocolState : byte
{
    NotApproved,
    InApproval,
    Approved
}
