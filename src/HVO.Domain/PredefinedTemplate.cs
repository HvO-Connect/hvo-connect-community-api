using System.Text.Json.Serialization;

namespace HVO.Domain;

// A predefined template. The files and the response have the same format.
public class PredefinedTemplate
{
    [JsonPropertyName("id")] public string Id { get; set; }

    [JsonPropertyName("version")] public int Version { get; set; }

    [JsonPropertyName("templateModel")] public TemplateModel TemplateModel { get; set; }
}
