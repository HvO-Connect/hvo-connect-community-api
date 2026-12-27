using HVO.Domain;
using Microsoft.AspNetCore.Mvc;

namespace API.Tests.StatisticTests;

// Averages for weekdays and hours
public class StatisticCalculationTests : StatisticControllerTestBase
{
    #region Weekday Statistics Tests

    [Fact]
    public async Task GetGroupStatistic_ShouldCalculateCorrectWeekdayAverages()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";

        // 2024-01-01 is a Monday.
        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc)), // Monday
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 14, 0, 0, DateTimeKind.Utc)), // Monday
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 8, 9, 0, 0, DateTimeKind.Utc)),  // Monday
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 2, 11, 0, 0, DateTimeKind.Utc)), // Tuesday
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 3, 15, 0, 0, DateTimeKind.Utc)), // Wednesday
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-14T00:00:00Z"; // 2 weeks

        var result = await Controller.GetGroupStatistic(templateId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(5, response.GetProperty("Count").GetInt32());

        var averagePerWeekday = response.GetProperty("AveragePerWeekday");
        Assert.True(averagePerWeekday.TryGetProperty("Monday", out var mondayAvg));
        Assert.True(mondayAvg.GetDouble() > 0); // 3 protocols on 2 Mondays
    }

    [Fact]
    public async Task GetGroupStatistic_ShouldIncludeAllWeekdays_InStatistics()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc)), // Monday
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 2, 10, 0, 0, DateTimeKind.Utc)), // Tuesday
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 3, 10, 0, 0, DateTimeKind.Utc)), // Wednesday
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 4, 10, 0, 0, DateTimeKind.Utc)), // Thursday
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 5, 10, 0, 0, DateTimeKind.Utc)), // Friday
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 6, 10, 0, 0, DateTimeKind.Utc)), // Saturday
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 7, 10, 0, 0, DateTimeKind.Utc)), // Sunday
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-07T00:00:00Z";

        var result = await Controller.GetGroupStatistic(templateId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        var averagePerWeekday = response.GetProperty("AveragePerWeekday");
        var weekdays = new[] { "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" };

        foreach (var weekday in weekdays)
        {
            Assert.True(averagePerWeekday.TryGetProperty(weekday, out _), $"Weekday {weekday} should exist");
        }
    }

    #endregion

    #region Hourly Statistics Tests

    [Fact]
    public async Task GetGroupStatistic_ShouldCalculateCorrectHourlyAveragesByWeekday()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 9, 0, 0, DateTimeKind.Utc)),  // Monday, 9:00
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 9, 30, 0, DateTimeKind.Utc)), // Monday, 9:30
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 14, 0, 0, DateTimeKind.Utc)), // Monday, 14:00
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 8, 9, 0, 0, DateTimeKind.Utc)),  // Monday of the next week, 9:00
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-14T00:00:00Z";

        var result = await Controller.GetGroupStatistic(templateId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        var averagePerHourByWeekday = response.GetProperty("AveragePerHourByWeekday");
        Assert.True(averagePerHourByWeekday.TryGetProperty("Monday", out var mondayHours));

        // 3 protocols on 2 Mondays
        Assert.True(mondayHours.TryGetProperty("9", out var hour9));
        Assert.True(hour9.GetDouble() > 0);
    }

    [Fact]
    public async Task GetGroupStatistic_ShouldIncludeAll24Hours_InHourlyStatistics()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 12, 0, 0, DateTimeKind.Utc)),
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-01T00:00:00Z";

        var result = await Controller.GetGroupStatistic(templateId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        var averagePerHourByWeekday = response.GetProperty("AveragePerHourByWeekday");
        Assert.True(averagePerHourByWeekday.TryGetProperty("Monday", out var mondayHours));

        for (var hour = 0; hour < 24; hour++)
        {
            Assert.True(mondayHours.TryGetProperty(hour.ToString(), out _), $"Hour {hour} should exist");
        }
    }

    #endregion

    #region Average Calculation Tests

    [Fact]
    public async Task GetGroupStatistic_ShouldRoundAveragePerDayToTwoDecimals()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc)),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 11, 0, 0, DateTimeKind.Utc)),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 12, 0, 0, DateTimeKind.Utc)),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 2, 10, 0, 0, DateTimeKind.Utc)),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 2, 11, 0, 0, DateTimeKind.Utc)),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 3, 10, 0, 0, DateTimeKind.Utc)),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 3, 11, 0, 0, DateTimeKind.Utc)),
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-03T00:00:00Z";

        var result = await Controller.GetGroupStatistic(templateId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        var averagePerDay = response.GetProperty("AveragePerDay").GetDouble();
        Assert.Equal(2.33, averagePerDay); // 7 / 3
    }

    [Fact]
    public async Task GetGroupStatistic_ShouldRoundAveragePerWeekdayToTwoDecimals()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc)), // Monday
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 11, 0, 0, DateTimeKind.Utc)), // Monday
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 8, 10, 0, 0, DateTimeKind.Utc)), // Monday
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 8, 11, 0, 0, DateTimeKind.Utc)), // Monday
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 15, 10, 0, 0, DateTimeKind.Utc)), // Monday
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-21T00:00:00Z"; // 3 weeks

        var result = await Controller.GetGroupStatistic(templateId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        var averagePerWeekday = response.GetProperty("AveragePerWeekday");
        Assert.True(averagePerWeekday.TryGetProperty("Monday", out var mondayAvg));
        Assert.Equal(1.67, mondayAvg.GetDouble()); // 5 / 3
    }

    #endregion
}

