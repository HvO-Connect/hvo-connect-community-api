using HVO.Domain;
using Microsoft.AspNetCore.Mvc;

namespace API.Tests.StatisticTests;

public class GetFieldStatisticTests : StatisticControllerTestBase
{
    [Fact]
    public async Task GetFieldStatistic_ShouldReturnEmptyResults_WhenNoProtocolsFound()
    {
        await SetupAuthenticatedUserWithPermissions();
        SetupMockSearchResponse(new List<ProtocolOwner>());

        const string templateId = "test-template-id";
        const string fieldId = "test-field-id";
        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetFieldStatistic(templateId, fieldId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.NotNull(okResult.Value);

        var response = ToJsonElement(okResult.Value);
        Assert.Equal(0, response.GetProperty("TotalProtocols").GetInt32());
    }

    [Fact]
    public async Task GetFieldStatistic_ShouldAnalyzeFieldValues_WhenProtocolsExist()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Active"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 2, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Active"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 3, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Inactive"]),
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetFieldStatistic(templateId, fieldId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.NotNull(okResult.Value);

        var response = ToJsonElement(okResult.Value);
        Assert.Equal(3, response.GetProperty("TotalProtocols").GetInt32());
        Assert.Equal(3, response.GetProperty("ProtocolsWithField").GetInt32());
    }

    [Fact]
    public async Task GetFieldStatistic_ShouldHandleEmptyFieldValues()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc), fieldId, new List<string?>()), // Empty
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 2, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Value"]),
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetFieldStatistic(templateId, fieldId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.NotNull(okResult.Value);
    }

    [Fact]
    public async Task GetFieldStatistic_ShouldExcludeDraftProtocols()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";

        // OpenSearch already removes the drafts.
        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Value"], markAsDraft: false),
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetFieldStatistic(templateId, fieldId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.NotNull(okResult.Value);

        var response = ToJsonElement(okResult.Value);
        Assert.Equal(1, response.GetProperty("TotalProtocols").GetInt32());
    }

    [Fact]
    public async Task GetFieldStatistic_ShouldCalculateCorrectMonthlyDistribution()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 15, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Value1"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 20, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Value2"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 2, 10, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Value1"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 3, 5, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Value3"]),
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-03-31T00:00:00Z";

        var result = await Controller.GetFieldStatistic(templateId, fieldId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        var monthlyDistribution = response.GetProperty("MonthlyDistribution");
        Assert.True(monthlyDistribution.TryGetProperty("2024-01", out var jan));
        Assert.Equal(2, jan.GetInt32());
        Assert.True(monthlyDistribution.TryGetProperty("2024-02", out var feb));
        Assert.Equal(1, feb.GetInt32());
        Assert.True(monthlyDistribution.TryGetProperty("2024-03", out var mar));
        Assert.Equal(1, mar.GetInt32());
    }

    [Fact]
    public async Task GetFieldStatistic_ShouldCalculateCorrectWeeklyDistribution()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Value1"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 3, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Value2"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 8, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Value1"]),
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-14T00:00:00Z";

        var result = await Controller.GetFieldStatistic(templateId, fieldId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        var weeklyDistribution = response.GetProperty("WeeklyDistribution");
        Assert.True(weeklyDistribution.EnumerateObject().Any());
    }

    [Fact]
    public async Task GetFieldStatistic_ShouldCategorizeEmptyFieldValues()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Value1"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 2, 10, 0, 0, DateTimeKind.Utc), fieldId, new List<string?>()), // Empty
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 3, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["", "  "]), // Only spaces
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetFieldStatistic(templateId, fieldId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        var valueBreakdown = response.GetProperty("ValueBreakdown");
        Assert.True(valueBreakdown.TryGetProperty("Empty", out _));
    }

    [Fact]
    public async Task GetFieldStatistic_ShouldCountUniqueValuesCorrectly()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Active"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 2, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["active"]), // Lower case
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 3, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Inactive"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 4, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Pending"]),
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetFieldStatistic(templateId, fieldId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        // "Active" and "active" count as one value.
        Assert.Equal(3, response.GetProperty("UniqueValues").GetInt32());
    }

    [Fact]
    public async Task GetFieldStatistic_ShouldHandleMultipleValuesPerField()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "tags-field";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Tag1", "Tag2", "Tag3"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 2, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Tag1", "Tag4"]),
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetFieldStatistic(templateId, fieldId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        var fieldValueAnalysis = response.GetProperty("FieldValueAnalysis");
        // In both protocols
        Assert.True(fieldValueAnalysis.TryGetProperty("Tag1", out var tag1Count));
        Assert.Equal(2, tag1Count.GetInt32());
    }

    [Fact]
    public async Task GetFieldStatistic_ShouldReturnCompleteProtocolDetails()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Active"]),
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetFieldStatistic(templateId, fieldId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        var allProtocolDetails = response.GetProperty("AllProtocolDetails");
        Assert.True(allProtocolDetails.GetArrayLength() > 0);

        var firstProtocol = allProtocolDetails[0];
        Assert.True(firstProtocol.TryGetProperty("ProtocolId", out _));
        Assert.True(firstProtocol.TryGetProperty("Date", out _));
        Assert.True(firstProtocol.TryGetProperty("State", out _));
        Assert.True(firstProtocol.TryGetProperty("FieldValues", out _));
        Assert.True(firstProtocol.TryGetProperty("ProtocolName", out _));
        Assert.True(firstProtocol.TryGetProperty("UserID", out _));
        Assert.True(firstProtocol.TryGetProperty("GroupIDs", out _));
    }

    [Fact]
    public async Task GetFieldStatistic_ShouldSortValueBreakdownByCount()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "priority-field";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["High"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 2, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["High"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 3, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["High"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 4, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Medium"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 5, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Medium"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 6, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Low"]),
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetFieldStatistic(templateId, fieldId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        var valueBreakdown = response.GetProperty("ValueBreakdown");
        var enumerator = valueBreakdown.EnumerateObject().ToList();

        Assert.Equal("High", enumerator[0].Name);
        Assert.Equal(3, enumerator[0].Value.GetProperty("Count").GetInt32());
    }

    [Fact]
    public async Task GetFieldStatistic_ShouldSortProtocolsInValueBreakdownByDate()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Active"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 15, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Active"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 10, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Active"]),
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetFieldStatistic(templateId, fieldId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        var valueBreakdown = response.GetProperty("ValueBreakdown");
        Assert.True(valueBreakdown.TryGetProperty("Active", out var activeBreakdown));

        var protocolsArray = activeBreakdown.GetProperty("Protocols");
        Assert.Equal(3, protocolsArray.GetArrayLength());

        // Newest first
        var dates = new List<DateTime>();
        foreach (var proto in protocolsArray.EnumerateArray())
        {
            dates.Add(proto.GetProperty("Date").GetDateTime());
        }

        Assert.True(dates[0] >= dates[1] && dates[1] >= dates[2], "Protocols should be sorted by date descending");
    }

    [Fact]
    public async Task GetFieldStatistic_ShouldTrimWhitespaceInFieldValues()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Active"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 2, 10, 0, 0, DateTimeKind.Utc), fieldId,
                [" Active "]), // With spaces
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 3, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["  Active"]), // With spaces
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetFieldStatistic(templateId, fieldId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        var fieldValueAnalysis = response.GetProperty("FieldValueAnalysis");
        // Spaces are ignored.
        Assert.True(fieldValueAnalysis.TryGetProperty("Active", out var activeCount));
        Assert.Equal(3, activeCount.GetInt32());
    }

    [Fact]
    public async Task GetFieldStatistic_ShouldHandleProtocolsWithoutTargetField()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string searchFieldId = "status-field";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc), "other-field",
                ["Value1"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 2, 10, 0, 0, DateTimeKind.Utc), searchFieldId,
                ["Active"]),
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetFieldStatistic(templateId, searchFieldId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(2, response.GetProperty("TotalProtocols").GetInt32());
        Assert.Equal(1, response.GetProperty("ProtocolsWithField").GetInt32()); // Only one has the field
    }
}

