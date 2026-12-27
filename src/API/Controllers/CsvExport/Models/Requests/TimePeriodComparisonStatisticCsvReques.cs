namespace API.Controllers.CsvExport.Models.Requests;

public sealed class TimePeriodComparisonStatisticCsvRequest : CsvStatisticRequestBase
{
    public required DateTimeOffset FirstPeriodStart { get; init; }

    public required DateTimeOffset FirstPeriodEnd { get; init; }

    public required DateTimeOffset SecondPeriodStart { get; init; }

    public required DateTimeOffset SecondPeriodEnd { get; init; }
}