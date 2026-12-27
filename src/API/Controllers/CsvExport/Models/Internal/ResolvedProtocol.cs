using HVO.Domain;

namespace API.Controllers.CsvExport.Models.Internal;

public sealed class ResolvedProtocol
{
    public required string ProtocolId { get; init; }

    public required string TemplateId { get; init; }

    public required int TemplateVersion { get; init; }

    public required DateTime Date { get; init; }

    public required string UserId { get; init; }

    public required string GroupId { get; init; }

    public required ProtocolOwner Protocol { get; init; }
}