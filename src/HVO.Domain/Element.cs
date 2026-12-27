using System.Text.Json.Serialization;
using HVO.Domain.Conditions;

namespace HVO.Domain;

public class Element
{
    [JsonPropertyName("Name")] public string Name { get; set; }

    [JsonPropertyName("ID")] public string ID { get; set; }

    [JsonPropertyName("Type")] public string Type { get; set; }

    [JsonPropertyName("Regex")] public string? Regex { get; set; }

    [JsonPropertyName("Mandatory")] public bool? Mandatory { get; set; }

    [JsonPropertyName("AbleToDeactivateMandatory")]
    public bool? AbleToDeactivateMandatory { get; set; }

    [JsonPropertyName("Options")] public List<string>? Options { get; set; }

    [JsonPropertyName("OwnText")] public bool? OwnText { get; set; }

    [JsonPropertyName("Visibility")] public VisibilityRule? Visibility { get; set; }

    [JsonPropertyName("MandatoryOffIf")] public ConditionGroup? MandatoryOffIf { get; set; }
}
