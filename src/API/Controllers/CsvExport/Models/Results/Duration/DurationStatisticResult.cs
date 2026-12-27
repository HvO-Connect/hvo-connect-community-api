namespace API.Controllers.CsvExport.Models.Results;

public sealed class DurationStatisticResult
{
    public required StatisticResultMetadata Metadata { get; init; }

    public required DurationPointDefinition Begin { get; init; }

    public required DurationPointDefinition End { get; init; }

    // Start and end use the date of the same field. If the end is before the start, it is on the next day.
    public required bool SameDateSource { get; init; }

    public required int ProtocolsCounted { get; init; }

    public required int ProtocolsWithoutField { get; init; }

    public required int ProtocolsWithMissingValue { get; init; }

    public required int ProtocolsWithInvalidValue { get; init; }

    public required int ProtocolsWithEndBeforeBegin { get; init; }

    public required int ProtocolsWithEndOnNextDay { get; init; }

    // All values in minutes
    public required NumericFieldAnalysisData Statistics { get; init; }

    // One row for each protocol, also for protocols that are not counted.
    public required IReadOnlyList<DurationProtocolEntry> Entries { get; init; }
}
