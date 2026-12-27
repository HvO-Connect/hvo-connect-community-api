namespace API.Controllers.CsvExport.Models.Internal;

public sealed class NormalizedSimpleFieldValue
{
    public required string ProtocolId { get; init; }

    public required string Value { get; init; }
}