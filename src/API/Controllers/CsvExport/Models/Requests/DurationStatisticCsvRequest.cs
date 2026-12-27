namespace API.Controllers.CsvExport.Models.Requests;

public sealed class DurationStatisticCsvRequest : SinglePeriodCsvStatisticRequestBase
{
    public required DurationPointRequest Begin { get; init; }

    public required DurationPointRequest End { get; init; }
}
