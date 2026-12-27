namespace API.Controllers.CsvExport.Models.Internal;

public sealed class ProtocolGroupBucket
{
    public required string TemplateId { get; init; }

    public required string TemplateName { get; init; }
    public required Guid GroupId { get; init; }

    public required string GroupName { get; init; }

    public required IReadOnlyList<ResolvedProtocol> Protocols { get; init; }
}