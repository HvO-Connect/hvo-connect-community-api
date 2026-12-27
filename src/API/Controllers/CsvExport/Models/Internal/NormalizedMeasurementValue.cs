namespace API.Controllers.CsvExport.Models.Internal;

public sealed class NormalizedMeasurementValue
{
    public required string ProtocolId { get; init; }

    public required string ParameterType { get; init; }

    public string? DisplayName { get; init; }

    public decimal? NumericValue { get; init; }

    public bool IsLowMarker { get; init; }

    public bool IsHighMarker { get; init; }
}
