using API.Controllers.CsvExport.Evaluator;
using HVO.Domain;
using Xunit;

namespace API.Tests.CsvExportTests;

public class BasicStatisticEvaluatorTests
{
    private static readonly Guid GroupId = Guid.NewGuid();

    [Fact]
    public void Evaluate_ComputesWeekdayHourAndApprovalCounts()
    {
        // d4 is exactly one week after d1, so it has the same weekday.
        var d1 = new DateTime(2026, 1, 5, 8, 15, 0, DateTimeKind.Utc);
        var d2 = new DateTime(2026, 1, 5, 14, 30, 0, DateTimeKind.Utc);
        var d3 = new DateTime(2026, 1, 6, 8, 0, 0, DateTimeKind.Utc);
        var d4 = new DateTime(2026, 1, 12, 9, 0, 0, DateTimeKind.Utc);

        var protocols = new[]
        {
            CsvExportFixtures.CreateProtocol("p1", "tpl-1", 1, d1, GroupId.ToString(), ProtocolState.NotApproved),
            CsvExportFixtures.CreateProtocol("p2", "tpl-1", 1, d2, GroupId.ToString(), ProtocolState.Approved),
            CsvExportFixtures.CreateProtocol("p3", "tpl-1", 1, d3, GroupId.ToString(), ProtocolState.InApproval),
            CsvExportFixtures.CreateProtocol("p4", "tpl-1", 1, d4, GroupId.ToString(), ProtocolState.Approved)
        };

        var bucket = CsvExportFixtures.CreateBucket("tpl-1", "Test Vorlage", GroupId, "Test Gruppe", protocols);
        var evaluator = new BasicStatisticEvaluator();

        var result = evaluator.Evaluate(bucket, d1, d4);

        Assert.Equal(4, result.Metadata.TotalProtocols);
        Assert.Equal(1, result.Metadata.NotApprovedCount);
        Assert.Equal(1, result.Metadata.InApprovalCount);
        Assert.Equal(2, result.Metadata.ApprovedCount);
        Assert.Equal((DateTimeOffset)d1, result.Metadata.FirstProtocolDate);
        Assert.Equal((DateTimeOffset)d4, result.Metadata.LastProtocolDate);

        Assert.Equal(3, result.ProtocolsByWeekday[d1.DayOfWeek]);
        Assert.Equal(1, result.ProtocolsByWeekday[d3.DayOfWeek]);
        Assert.Equal(4, result.ProtocolsByWeekday.Values.Sum());

        Assert.Equal(2, result.ProtocolsByHourOfDay[8]);
        Assert.Equal(1, result.ProtocolsByHourOfDay[14]);
        Assert.Equal(1, result.ProtocolsByHourOfDay[9]);
        Assert.Equal(4, result.ProtocolsByHourOfDay.Values.Sum());
    }

    [Fact]
    public void Evaluate_EmptyBucket_ReturnsZeroCountsAndNullDates()
    {
        var bucket = CsvExportFixtures.CreateBucket("tpl-1", "Test Vorlage", GroupId, "Test Gruppe", []);
        var evaluator = new BasicStatisticEvaluator();

        var start = DateTimeOffset.UtcNow.AddDays(-7);
        var end = DateTimeOffset.UtcNow;

        var result = evaluator.Evaluate(bucket, start, end);

        Assert.Equal(0, result.Metadata.TotalProtocols);
        Assert.Equal(0, result.Metadata.NotApprovedCount);
        Assert.Equal(0, result.Metadata.InApprovalCount);
        Assert.Equal(0, result.Metadata.ApprovedCount);
        Assert.Null(result.Metadata.FirstProtocolDate);
        Assert.Null(result.Metadata.LastProtocolDate);
        Assert.All(result.ProtocolsByWeekday.Values, count => Assert.Equal(0, count));
        Assert.All(result.ProtocolsByHourOfDay.Values, count => Assert.Equal(0, count));
    }
}
