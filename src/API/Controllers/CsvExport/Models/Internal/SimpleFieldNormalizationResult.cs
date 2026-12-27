namespace API.Controllers.CsvExport.Models.Internal;

public sealed class SimpleFieldNormalizationResult
{
    public required IReadOnlyList<NormalizedSimpleFieldValue> Values
    {
        get;
        init;
    }

    public required int InvalidValueCount { get; init; }
}