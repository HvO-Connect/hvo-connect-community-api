namespace API.Controllers.CsvExport.Models.Requests;

public sealed class FieldSumStatisticCsvRequest : SinglePeriodCsvStatisticRequestBase
{
    public required string FieldId { get; init; }
}
