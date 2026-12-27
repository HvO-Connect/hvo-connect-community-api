namespace API.Controllers.CsvExport.Models.Results;

public sealed class FieldAnalysisStatisticResult
{
    public required StatisticResultMetadata Metadata { get; init; }

    public required string FieldId { get; init; }

    public required string FieldName { get; init; }

    public required string FieldType { get; init; }

    public required int ProtocolsWithField { get; init; }

    public required int ProtocolsWithoutField { get; init; }

    public required int ProtocolsWithValue { get; init; }

    public required int ProtocolsWithoutValue { get; init; }

    public required int EvaluatedValueCount { get; init; }

    public required int InvalidValueCount { get; init; }

    public required FieldAnalysisData Analysis { get; init; }
}