namespace API.Controllers.CsvExport.Models.Results;

public sealed record DurationProtocolEntry(
    string ProtocolId,
    DateTimeOffset ProtocolDate,
    DateTime? Begin,
    DateTime? End,
    decimal? Minutes,
    bool EndMovedToNextDay,
    DurationEntryStatus Status,
    IReadOnlyList<DurationIssue> Issues);
