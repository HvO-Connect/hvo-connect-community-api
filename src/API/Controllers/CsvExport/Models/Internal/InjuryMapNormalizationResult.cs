namespace API.Controllers.CsvExport.Models.Internal;

public sealed class InjuryMapNormalizationResult
{
    public required IReadOnlyList<NormalizedSimpleFieldValue> Labels { get; init; }

    public required IReadOnlyList<decimal> MarkerCountsPerProtocol { get; init; }

    public required IReadOnlySet<string> ProtocolIds { get; init; }

    public required int InvalidValueCount { get; init; }
}
