namespace API.Controllers.CsvExport.Models.Internal;

public sealed class MeasurementNormalizationResult
{
    public required IReadOnlyList<NormalizedMeasurementValue> Values { get; init; }

    public required int InvalidValueCount { get; init; }
}
