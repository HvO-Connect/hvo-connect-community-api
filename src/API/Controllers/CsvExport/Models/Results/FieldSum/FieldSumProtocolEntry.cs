namespace API.Controllers.CsvExport.Models.Results;

public sealed record FieldSumProtocolEntry(
    string ProtocolId,
    DateTimeOffset ProtocolDate,
    string RawValue,
    decimal? NumericValue,
    FieldSumEntryStatus Status);
