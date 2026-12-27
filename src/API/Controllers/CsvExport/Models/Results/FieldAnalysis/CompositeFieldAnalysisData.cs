namespace API.Controllers.CsvExport.Models.Results;

public sealed record CompositeFieldAnalysisData(
    IReadOnlyList<CompositeFieldAnalysisItem> Items)
    : FieldAnalysisData;