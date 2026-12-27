namespace API.Controllers.CsvExport.Models.Requests;

public sealed class FieldAnalysisStatisticCsvRequest : SinglePeriodCsvStatisticRequestBase
{
        public required string FieldId { get; init; }
}