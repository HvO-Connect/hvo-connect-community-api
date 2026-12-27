using System.Text.Json.Serialization;

namespace HVO.Domain.Conditions;

// An old rule that could not be converted exactly. It is stored until an admin marks it as done.
public class ConversionWarning
{
    // Two rules show and hide the same field. The last one counts.
    public const string MixedShowHide = "mixedShowHide";

    // The fields depended on each other, so the conditions were removed and the field stays visible.
    public const string CycleRemoved = "cycleRemoved";

    // Old rules for "No" also applied without an answer, the new ones need a "No".
    public const string YesNoUnansweredChanged = "yesNoUnansweredChanged";

    // The field that starts the rule no longer exists, so the rule was removed.
    public const string TriggerMissing = "triggerMissing";

    // The new format does not support this rule, so it was removed.
    public const string UnsupportedRule = "unsupportedRule";

    [JsonPropertyName("TargetId")] public string TargetId { get; set; } = string.Empty;
    [JsonPropertyName("Code")] public string Code { get; set; } = string.Empty;
}
