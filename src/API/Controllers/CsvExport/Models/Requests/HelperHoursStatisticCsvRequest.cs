namespace API.Controllers.CsvExport.Models.Requests;

public sealed class HelperHoursStatisticCsvRequest : SinglePeriodCsvStatisticRequestBase
{
    // Id of the field (MultipleHelperHours)
    public required string FieldId { get; init; }
}
