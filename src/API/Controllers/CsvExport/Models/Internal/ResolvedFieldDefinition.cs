namespace API.Controllers.CsvExport.Models.Internal;

public sealed class ResolvedFieldDefinition
{
    public required string FieldId { get; init; }

    public required string DisplayName { get; init; }

    public required string FieldType { get; init; }

    public required IReadOnlySet<int> TemplateVersionsWithField
    {
        get;
        init;
    }
}