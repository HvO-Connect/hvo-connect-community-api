namespace API.Controllers.CsvExport.Models.Results;

public sealed class FieldSumStatisticResult
{
    public required StatisticResultMetadata Metadata { get; init; }

    public required string FieldId { get; init; }

    public required string FieldName { get; init; }

    public required string FieldType { get; init; }

    public required int ProtocolsWithField { get; init; }

    public required int ProtocolsWithoutField { get; init; }

    public required int ProtocolsWithNumber { get; init; }

    public required int ProtocolsWithoutValue { get; init; }

    public required int ProtocolsWithInvalidValue { get; init; }

    public required NumericFieldAnalysisData Statistics { get; init; }

    // One row for each protocol, also for protocols that are not counted.
    public required IReadOnlyList<FieldSumProtocolEntry> Entries { get; init; }
}
