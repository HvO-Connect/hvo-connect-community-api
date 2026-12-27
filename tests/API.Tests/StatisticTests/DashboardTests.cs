using System;
using System.Collections.Generic;
using API.Controllers;
using Xunit;

namespace API.Tests.StatisticTests;

public class DashboardTests
{
    private static readonly DateTime Now = new(2026, 10, 13, 14, 32, 0);

    [Fact]
    public void Periods_Today_ComparesWithYesterdayUntilSameTime()
    {
        var p = StatisticController.ComputeDashboardPeriods(Now, StatisticController.DashboardRange.Today);

        Assert.Equal(new DateTime(2026, 10, 13), p.From);
        Assert.Equal(new DateTime(2026, 10, 14), p.To);
        Assert.Equal(new DateTime(2026, 10, 12), p.PreviousFrom);
        Assert.Equal(new DateTime(2026, 10, 12, 14, 32, 0), p.PreviousTo);
    }

    [Fact]
    public void Periods_Week_IsTodayAndSixDaysBefore_ComparedWithTheSevenDaysBefore()
    {
        var p = StatisticController.ComputeDashboardPeriods(Now, StatisticController.DashboardRange.Week);

        Assert.Equal(new DateTime(2026, 10, 7), p.From);
        Assert.Equal(new DateTime(2026, 10, 14), p.To);
        Assert.Equal(new DateTime(2026, 9, 30), p.PreviousFrom);
        Assert.Equal(new DateTime(2026, 10, 7), p.PreviousTo);
    }

    [Fact]
    public void Periods_Month_StartsAfterSameDayOfPreviousMonth_ComparedWithTheMonthBefore()
    {
        var p = StatisticController.ComputeDashboardPeriods(Now, StatisticController.DashboardRange.Month);

        Assert.Equal(new DateTime(2026, 9, 14), p.From);
        Assert.Equal(new DateTime(2026, 10, 14), p.To);
        Assert.Equal(new DateTime(2026, 8, 14), p.PreviousFrom);
        Assert.Equal(new DateTime(2026, 9, 14), p.PreviousTo);
    }

    [Theory]
    [InlineData("today", true)]
    [InlineData(" Week ", true)]
    [InlineData("MONTH", true)]
    [InlineData("year", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TryParseDashboardRange_AcceptsOnlyTheThreeRanges(string? value, bool expected)
    {
        Assert.Equal(expected, StatisticController.TryParseDashboardRange(value, out _));
    }

    [Fact]
    public void TopEntries_TakesFiveByCount_RestAddsUpToTheTotal()
    {
        var counts = new Dictionary<string, long>
        {
            ["a"] = 1, ["b"] = 7, ["c"] = 3, ["d"] = 3, ["e"] = 10, ["f"] = 2, ["g"] = 4
        };
        var names = new Dictionary<string, string> { ["a"] = "A", ["b"] = "B", ["c"] = "C", ["d"] = "D", ["e"] = "E", ["f"] = "F" };

        var (top, moreCount, moreProtocols) = StatisticController.TopEntries(counts, names);

        Assert.Equal(new[] { "e", "b", "g", "c", "d" }, top.ConvertAll(t => t.Id));
        Assert.Equal("g", top[2].Name); // The id is shown if the name is unknown
        Assert.Equal(2, moreCount);
        Assert.Equal(3, moreProtocols); // f (2) + a (1)
    }

    [Fact]
    public void TopEntries_FewerThanFive_NoRest()
    {
        var (top, moreCount, moreProtocols) = StatisticController.TopEntries(
            new Dictionary<string, long> { ["x"] = 2 }, new Dictionary<string, string> { ["x"] = "X" });

        Assert.Single(top);
        Assert.Equal(0, moreCount);
        Assert.Equal(0, moreProtocols);
    }
}
