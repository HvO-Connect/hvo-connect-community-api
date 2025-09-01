using System.Text.Json.Serialization;

namespace HVO.Domain;

public class Action
{
    [JsonPropertyName("Type")] public string Type { get; set; }

    [JsonPropertyName("User")] public List<string>? User { get; set; }

    [JsonPropertyName("Group")] public List<string>? Group { get; set; }

    [JsonPropertyName("Conditions")] public List<Condition>? Conditions { get; set; }
}
