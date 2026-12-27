namespace API.Controllers.CsvExport.Models.Internal;

public sealed class NumericFieldValueSet
{
    public required IReadOnlyList<decimal> Values { get; init; }

    public required IReadOnlySet<string> ProtocolIds { get; init; }

    public required int InvalidValueCount { get; init; }
}
