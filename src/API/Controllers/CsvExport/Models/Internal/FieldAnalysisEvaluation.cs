using API.Controllers.CsvExport.Models.Results;

namespace API.Controllers.CsvExport.Models.Internal;

public sealed class FieldAnalysisEvaluation
{
    public required FieldAnalysisData Analysis { get; init; }

    // Protocols with at least one valid value.
    public required IReadOnlySet<string> ProtocolIdsWithValue { get; init; }

    // Number of values that could be used
    public required int EvaluatedValueCount { get; init; }

    // Number of invalid values.
    public required int InvalidValueCount { get; init; }
}