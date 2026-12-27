namespace API.Controllers.CsvExport.Models.Results;

// "Subject" says in the CSV what was counted, for example "Messwerte".
public sealed record NumericFieldAnalysisData(
    int ValidValueCount,
    string Subject,
    decimal? Sum,
    decimal? Minimum,
    decimal? Maximum,
    decimal? Average,
    decimal? Median,
    string? Unit)
    : FieldAnalysisData;