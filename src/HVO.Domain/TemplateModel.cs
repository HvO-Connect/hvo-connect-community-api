using System.Text.Json.Serialization;

namespace HVO.Domain;

public class TemplateModel
{
    [JsonPropertyName("Language")] public string Language { get; set; }
    [JsonPropertyName("ApprovalProcess")] public bool ApprovalProcess { get; set; }
    [JsonPropertyName("Name")] public string Name { get; set; }
    [JsonPropertyName("NameFieldOfProtocol")] public List<string> NameFieldOfProtocol { get; set; }

    [JsonPropertyName("Description")] public string Description { get; set; }

    [JsonPropertyName("GroupIds")] public ICollection<string> GroupIds { get; set; }

    [JsonPropertyName("Actions")] public List<Action>? Actions { get; set; }

    [JsonPropertyName("Schema")] public List<Schema> Schema { get; set; }
}
