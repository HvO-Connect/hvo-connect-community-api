namespace API.Controllers.CsvExport.Models.Requests;

public abstract class SinglePeriodCsvStatisticRequestBase
    : CsvStatisticRequestBase
{
    public required DateTimeOffset StartTime { get; init; }

    public required DateTimeOffset EndTime { get; init; }
}