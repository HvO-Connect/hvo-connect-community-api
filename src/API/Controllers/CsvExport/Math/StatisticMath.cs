using API.Controllers.CsvExport.Models.Results;

namespace API.Controllers.CsvExport.Math;

public static class StatisticMath
{
    public static decimal? Sum(IReadOnlyCollection<decimal> values) =>
        values.Count == 0 ? null : values.Sum();

    public static decimal? Minimum(IReadOnlyCollection<decimal> values) =>
        values.Count == 0 ? null : values.Min();

    public static decimal? Maximum(IReadOnlyCollection<decimal> values) =>
        values.Count == 0 ? null : values.Max();

    public static decimal? Average(IReadOnlyCollection<decimal> values) =>
        values.Count == 0 ? null : values.Average();

    public static decimal? Median(IReadOnlyCollection<decimal> values)
    {
        if (values.Count == 0)
        {
            return null;
        }

        var sorted = values.Order().ToList();
        var middle = sorted.Count / 2;

        return sorted.Count % 2 == 0
            ? (sorted[middle - 1] + sorted[middle]) / 2m
            : sorted[middle];
    }

    public static decimal Percentage(int count, int total) =>
        total == 0 ? 0m : count * 100m / total;

    // Calculates the key figures. "subject" says in the CSV what was counted, for example "Messwerte". "includeSum"
    // is only true if a sum makes sense, for example for volumes.
    public static NumericFieldAnalysisData Describe(
        IReadOnlyCollection<decimal> values,
        string subject,
        string? unit = null,
        bool includeSum = false)
    {
        return new NumericFieldAnalysisData(
            ValidValueCount: values.Count,
            Subject: subject,
            Sum: includeSum ? Sum(values) : null,
            Minimum: Minimum(values),
            Maximum: Maximum(values),
            Average: Average(values),
            Median: Median(values),
            Unit: unit);
    }
}
