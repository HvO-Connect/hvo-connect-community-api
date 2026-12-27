using System.Text.Json.Serialization;

namespace HVO.Domain.Conditions;

// A YesNo or Checkbox field has a certain value. Without an answer, YesNo never matches and Checkbox counts as false.
// Hidden fields never match.
public class FieldCondition
{
    [JsonPropertyName("FieldId")] public string FieldId { get; set; } = string.Empty;
    [JsonPropertyName("Operator")] public string Operator { get; set; } = ConditionKeys.OperatorEquals;
    [JsonPropertyName("Value")] public string Value { get; set; } = ConditionKeys.ValueTrue;
}
