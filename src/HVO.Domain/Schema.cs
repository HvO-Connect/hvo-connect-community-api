using System.Text.Json.Serialization;

namespace HVO.Domain;

public class Schema
{
    [JsonPropertyName("Name")] public string Name { get; set; }

    [JsonPropertyName("Elements")] public List<Element> Elements { get; set; }
}
