namespace API.Controllers.CsvExport.Models.Requests;

public sealed class FieldValueStatisticCsvRequest : SinglePeriodCsvStatisticRequestBase
{
    public required string FieldId { get; init; }

    public required string FieldValue { get; init; }
}