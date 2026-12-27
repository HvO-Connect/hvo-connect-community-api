using HVO.Domain;
using Microsoft.AspNetCore.Mvc;

namespace API.Tests.StatisticTests;

public class GetGroupStatisticTests : StatisticControllerTestBase
{
    [Fact]
    public async Task GetGroupStatistic_ShouldReturnEmptyStatistics_WhenNoProtocolsFound()
    {
        await SetupAuthenticatedUserWithPermissions();
        SetupMockSearchResponse(new List<ProtocolOwner>());

        const string templateId = "test-template-id";
        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetGroupStatistic(templateId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.NotNull(okResult.Value);

        var response = ToJsonElement(okResult.Value);
        Assert.Equal(0, response.GetProperty("Count").GetInt32());
        Assert.Equal(templateId, response.GetProperty("TemplateId").GetString());
        Assert.Equal(0.0, response.GetProperty("AveragePerDay").GetDouble());
    }

    [Fact]
    public async Task GetGroupStatistic_ShouldCalculateCorrectStatistics_WhenProtocolsExist()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc)),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 14, 0, 0, DateTimeKind.Utc)),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 2, 9, 0, 0, DateTimeKind.Utc)),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 3, 16, 0, 0, DateTimeKind.Utc)),
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-03T00:00:00Z";

        var result = await Controller.GetGroupStatistic(templateId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.NotNull(okResult.Value);

        var response = ToJsonElement(okResult.Value);
        Assert.Equal(4, response.GetProperty("Count").GetInt32());
        Assert.Equal(templateId, response.GetProperty("TemplateId").GetString());
        Assert.True(response.GetProperty("AveragePerDay").GetDouble() > 0);
    }

    [Fact]
    public async Task GetGroupStatistic_ShouldHandleSameStartAndEndDate()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc)),
        };

        SetupMockSearchResponse(protocols);

        const string sameDate = "2024-01-01T00:00:00Z";

        var result = await Controller.GetGroupStatistic(templateId, sameDate, sameDate);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.NotNull(okResult.Value);
    }

    [Theory]
    [InlineData("2024-01-01", "2024-01-31")] // Without a time
    [InlineData("2024-01-01T00:00:00", "2024-01-31T23:59:59")] // Local time
    [InlineData("2024-01-01T00:00:00+00:00", "2024-01-31T23:59:59+00:00")] // With an offset
    public async Task GetGroupStatistic_ShouldAcceptVariousDateFormats(string startTime, string endTime)
    {
        await SetupAuthenticatedUserWithPermissions();
        SetupMockSearchResponse(new List<ProtocolOwner>());

        const string templateId = "test-template-id";

        var result = await Controller.GetGroupStatistic(templateId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.NotNull(okResult.Value);
    }

    [Fact]
    public async Task GetGroupStatistic_ShouldHandleSingleDayRange()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 15, 8, 0, 0, DateTimeKind.Utc)),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 15, 12, 0, 0, DateTimeKind.Utc)),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 15, 18, 0, 0, DateTimeKind.Utc)),
        };

        SetupMockSearchResponse(protocols);

        const string sameDate = "2024-01-15T00:00:00Z";

        var result = await Controller.GetGroupStatistic(templateId, sameDate, sameDate);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(3, response.GetProperty("Count").GetInt32());
        // 3 protocols on 1 day
        Assert.Equal(3.0, response.GetProperty("AveragePerDay").GetDouble());
    }

    [Fact]
    public async Task GetGroupStatistic_ShouldHandleLongDateRange()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc)),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 6, 15, 10, 0, 0, DateTimeKind.Utc)),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 12, 31, 10, 0, 0, DateTimeKind.Utc)),
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-12-31T00:00:00Z";

        var result = await Controller.GetGroupStatistic(templateId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(3, response.GetProperty("Count").GetInt32());
        Assert.True(response.GetProperty("AveragePerDay").GetDouble() < 1); // 3 protocols in 366 days
    }
}

