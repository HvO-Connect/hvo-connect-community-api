namespace API.Controllers.CsvExport.Models.Results;

public enum HelperHoursEntryStatus
{
    Counted,
    Incomplete,
    InvalidTime,
    EndBeforeStart
}

// One helper entry of a protocol.
public sealed record HelperHoursEntry(
    string ProtocolId,
    DateTimeOffset ProtocolDate,
    string HelperName,
    DateTime? Start,
    DateTime? End,
    decimal? Minutes,
    HelperHoursEntryStatus Status);

// Sum of one person over all protocols.
public sealed record HelperHoursPerHelper(
    string Key,
    string HelperName,
    bool IsSystemUser,
    int EntryCount,
    decimal Minutes);

public sealed class HelperHoursStatisticResult
{
    public required StatisticResultMetadata Metadata { get; init; }

    public required string FieldId { get; init; }

    public required string FieldName { get; init; }

    public required int ProtocolsWithField { get; init; }

    public required int ProtocolsWithoutField { get; init; }

    public required int ProtocolsWithEntries { get; init; }

    public required int ProtocolsWithoutEntries { get; init; }

    public required int EntriesCounted { get; init; }

    public required int EntriesNotCounted { get; init; }

    // Sum of all counted entries in minutes.
    public required decimal TotalMinutes { get; init; }

    // The part of TotalMinutes that belongs to helpers without a user account.
    public required decimal UnregisteredMinutes { get; init; }

    // Users are counted by their id, entered names without upper and lower case. Different spellings of the same name
    // count twice.
    public required int DistinctHelpers { get; init; }

    public required IReadOnlyList<HelperHoursPerHelper> PerHelper { get; init; }

    // One row for each helper entry, also for entries that are not counted.
    public required IReadOnlyList<HelperHoursEntry> Entries { get; init; }
}
