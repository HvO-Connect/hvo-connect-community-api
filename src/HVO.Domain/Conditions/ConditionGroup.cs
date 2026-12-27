using System.Text.Json.Serialization;

namespace HVO.Domain.Conditions;

// Conditions of which all or any must be met
public class ConditionGroup
{
    [JsonPropertyName("Match")] public string Match { get; set; } = ConditionKeys.MatchAny;
    [JsonPropertyName("Conditions")] public List<FieldCondition> Conditions { get; set; } = [];
}
