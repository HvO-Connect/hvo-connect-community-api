namespace API.Controllers.CsvExport.Models.Results;

public sealed class BasicStatisticResult
{
    public required StatisticResultMetadata Metadata { get; init; }

    public required IReadOnlyDictionary<DayOfWeek, int>
        ProtocolsByWeekday
    {
        get;
        init;
    }

    public required IReadOnlyDictionary<int, int>
        ProtocolsByHourOfDay
    {
        get;
        init;
    }
}