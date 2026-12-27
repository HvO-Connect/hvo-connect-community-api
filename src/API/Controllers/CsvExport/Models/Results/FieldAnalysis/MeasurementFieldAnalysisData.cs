namespace API.Controllers.CsvExport.Models.Results;

public sealed record MeasurementFieldAnalysisData(
    IReadOnlyList<MeasurementAnalysisItem> Measurements)
    : FieldAnalysisData;