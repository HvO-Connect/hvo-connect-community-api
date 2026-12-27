namespace API.Controllers.CsvExport.Models.Results;

public sealed record DistributionFieldAnalysisData(
    IReadOnlyList<FieldValueDistributionItem> Values,
    string? MostFrequentValue,
    int MostFrequentCount)
    : FieldAnalysisData;