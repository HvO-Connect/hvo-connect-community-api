using System.Text.Json.Serialization;
using HVO.Domain.Conditions;

namespace HVO.Domain;

public class Schema
{
    [JsonPropertyName("Name")] public string Name { get; set; }

    [JsonPropertyName("Elements")] public List<Element> Elements { get; set; }

    // Old rules, only in stored templates. They are converted by LegacyRulesetConverter and never returned or saved.
    [JsonPropertyName("Ruleset"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Ruleset>? Ruleset { get; set; }

    // For the whole category. It can't depend on its own fields.
    [JsonPropertyName("Visibility")] public VisibilityRule? Visibility { get; set; }
}
