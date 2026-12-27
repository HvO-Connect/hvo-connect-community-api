namespace API.Controllers.CsvExport.Models.Internal;

public sealed class ResolvedFieldValue
{
    public required string ProtocolId { get; init; }

    public required int TemplateVersion { get; init; }

    public required DateTimeOffset ProtocolDate { get; init; }

    public required bool FieldExists { get; init; }

    public required IReadOnlyList<string?> Values { get; init; }

    public bool HasValue =>
        FieldExists &&
        Values.Any(value =>
            !string.IsNullOrWhiteSpace(value));
}