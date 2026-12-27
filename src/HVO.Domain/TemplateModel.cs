using System.Text.Json.Serialization;
using HVO.Domain.Conditions;

namespace HVO.Domain;

public class TemplateModel
{
    [JsonPropertyName("Language")] public string Language { get; set; }
    [JsonPropertyName("ApprovalProcess")] public bool ApprovalProcess { get; set; }
    [JsonPropertyName("Name")] public string Name { get; set; }
    [JsonPropertyName("NameFieldOfProtocol")] public List<string> NameFieldOfProtocol { get; set; }

    [JsonPropertyName("Description")] public string Description { get; set; }

    [JsonPropertyName("GroupIds")] public ICollection<string> GroupIds { get; set; }

    [JsonPropertyName("Actions")] public List<Action>? Actions { get; set; }

    [JsonPropertyName("Schema")] public List<Schema> Schema { get; set; }

    [JsonPropertyName("IsPredefined")] public bool IsPredefined { get; set; }

    [JsonPropertyName("EditInExpertMode")] public bool EditInExpertMode { get; set; }

    // Allows sharing approved protocols with a link. False for older templates.
    [JsonPropertyName("AllowSharing")] public bool AllowSharing { get; set; }

    [JsonPropertyName("Predefined")] public PredefinedTemplateReference? Predefined { get; set; }

    // Format of the conditions, always ConditionKeys.CurrentFormat in responses
    [JsonPropertyName("ConditionFormat")] public int? ConditionFormat { get; set; }

    // Old rules that could not be converted exactly. A client can only remove warnings. Null changes nothing.
    [JsonPropertyName("ConversionWarnings"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ConversionWarning>? ConversionWarnings { get; set; }
}
