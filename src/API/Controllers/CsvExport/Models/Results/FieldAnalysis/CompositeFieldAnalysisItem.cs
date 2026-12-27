namespace API.Controllers.CsvExport.Models.Results;

public sealed record CompositeFieldAnalysisItem(
    string Type,
    string DisplayName,
    FieldAnalysisData Analysis);