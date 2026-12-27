using System.Text.Json.Serialization;

namespace HVO.Domain;

public class Ruleset
{
    [JsonPropertyName("ID")] public string ID { get; set; }
    [JsonPropertyName("TriggerFieldId")] public string TriggerFieldId { get; set; }
    [JsonPropertyName("Condition")] public RuleCondition? Condition { get; set; }
    [JsonPropertyName("Actions")] public List<RuleAction>? Actions { get; set; }
}

public class RuleCondition
{
    [JsonPropertyName("Operator")] public string Operator { get; set; }
    [JsonPropertyName("Value")] public string? Value { get; set; }
}

public class RuleAction
{
    [JsonPropertyName("Type")] public string Type { get; set; }
    [JsonPropertyName("TargetFieldIds")] public List<string>? TargetFieldIds { get; set; }
}
