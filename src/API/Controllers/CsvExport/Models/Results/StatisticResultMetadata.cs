namespace API.Controllers.CsvExport.Models.Results;

public sealed class StatisticResultMetadata
{
    public required string TemplateId { get; init; }

    public required string TemplateName { get; init; }

    public required Guid GroupId { get; init; }

    public required string GroupName { get; init; }

    public required DateTimeOffset StartTime { get; init; }

    public required DateTimeOffset EndTime { get; init; }

    public required int TotalProtocols { get; init; }

    public required int NotApprovedCount { get; init; }

    public required int InApprovalCount { get; init; }

    public required int ApprovedCount { get; init; }

    public DateTimeOffset? FirstProtocolDate { get; init; }

    public DateTimeOffset? LastProtocolDate { get; init; }
}