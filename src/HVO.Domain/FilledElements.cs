using System.Text.Json.Serialization;

namespace HVO.Domain;

public class FilledElements
{
    [JsonPropertyName("ID")] public string ID { get; set; }
    [JsonPropertyName("Value")] public List<string?> Value { get; set; }
    [JsonPropertyName("DeactivateMandatory")] public bool? DeactivateMandatory { get; set; }
    [JsonPropertyName("MandatoryDeactivatedByRuleset")] public bool? MandatoryDeactivatedByRuleset { get; set; }
    [JsonPropertyName("HiddenByRuleset")] public bool? HiddenByRuleset { get; set; }
    [JsonPropertyName("History")] public List<FilledElementHistory>? History { get; set; }
}
