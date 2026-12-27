using System.Text.Json.Serialization;

namespace HVO.Domain;

// The predefined template and version that a template was imported from. This shows whether there is a newer version.
public class PredefinedTemplateReference
{
    [JsonPropertyName("Id")] public string Id { get; set; }

    [JsonPropertyName("Version")] public int Version { get; set; }
}
