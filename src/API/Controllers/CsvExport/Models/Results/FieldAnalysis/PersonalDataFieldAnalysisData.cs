namespace API.Controllers.CsvExport.Models.Results;

public sealed record PersonalDataFieldAnalysisData(
    NumericFieldAnalysisData? Age,
    DistributionFieldAnalysisData? Gender)
    : FieldAnalysisData;