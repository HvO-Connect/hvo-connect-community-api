namespace API.Controllers.CsvExport.Models.Results;

public sealed record FieldValueDistributionItem(
    string Value,
    int Count,
    decimal Percentage);