using System.Text.Json.Serialization;

namespace HVO.Domain;

public class Condition
{
    [JsonPropertyName("Field")] public string Field { get; set; }

    [JsonPropertyName("Answer")] public List<string> Answer { get; set; }

    [JsonPropertyName("User")] public List<string> User { get; set; }

    [JsonPropertyName("Group")] public List<string> Group { get; set; }
}
