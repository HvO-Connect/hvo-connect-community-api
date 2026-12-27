using System.Text.Json.Serialization;

namespace HVO.Domain.Conditions;

// Shows or hides a field or a category if the conditions are met. A field also needs a visible category.
public class VisibilityRule : ConditionGroup
{
    [JsonPropertyName("Mode"), JsonPropertyOrder(-1)] public string Mode { get; set; } = ConditionKeys.ShowIf;
}
