namespace API.Controllers.CsvExport.Models.Results;

public sealed record MeasurementAnalysisItem(
    string Type,
    string DisplayName,
    NumericFieldAnalysisData Statistics,
    int LowCount,
    int HighCount);