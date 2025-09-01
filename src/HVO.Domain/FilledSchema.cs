using System.Text.Json.Serialization;

namespace HVO.Domain;

public class FilledSchema
{
    [JsonPropertyName("Name")] public string Name { get; set; }

    [JsonPropertyName("Elements")] public List<FilledElements> Elements { get; set; }
    [JsonPropertyName("comment")] public string? comment { get; set; }
}
