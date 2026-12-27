using System.Text.Json.Serialization;

namespace HVO.Domain;

public class FilledElementHistory
{
    [JsonPropertyName("Value")] public List<string?> Value { get; set; }
    [JsonPropertyName("DeactivateMandatory")] public bool? DeactivateMandatory { get; set; }
    [JsonPropertyName("MandatoryDeactivatedByRuleset")] public bool? MandatoryDeactivatedByRuleset { get; set; }
    [JsonPropertyName("HiddenByRuleset")] public bool? HiddenByRuleset { get; set; }
    [JsonPropertyName("ModifiedAt")] public DateTime ModifiedAt { get; set; }
    [JsonPropertyName("ModifiedBy")] public string ModifiedBy { get; set; }
}
