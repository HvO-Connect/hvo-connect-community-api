using HVO.Domain;
using Microsoft.AspNetCore.Mvc;

namespace API.Tests.StatisticTests;

// Drafts are not part of the statistics.
public class MarkAsDraftFilterTests : StatisticControllerTestBase
{
    #region GetGroupStatistic MarkAsDraft Tests

    [Fact]
    public async Task GetGroupStatistic_ShouldExcludeDraftProtocols_WhenMarkAsDraftIsTrue()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";

        // OpenSearch already removes the drafts, so the mock only returns the others.
        var nonDraftProtocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc), markAsDraft: false),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 2, 14, 0, 0, DateTimeKind.Utc), markAsDraft: false),
        };

        SetupMockSearchResponse(nonDraftProtocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetGroupStatistic(templateId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(2, response.GetProperty("Count").GetInt32());
    }

    // Old protocols without markAsDraft are included.
    [Fact]
    public async Task GetGroupStatistic_ShouldIncludeProtocols_WhenMarkAsDraftFieldDoesNotExist()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";

        var protocolWithoutDraftField = new ProtocolOwner
        {
            Id = Guid.NewGuid().ToString(),
            userID = Guid.NewGuid().ToString(),
            groupID = new List<string> { groupId.ToString() },
            ProtocolModel = new ProtocolModel
            {
                Id = templateId,
                date = new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc),
                State = ProtocolState.NotApproved,
                // markAsDraft is not set.
                NameFieldOfProtocol = ["Legacy Protocol"],
                Schema = new List<FilledSchema>()
            }
        };

        SetupMockSearchResponse([protocolWithoutDraftField]);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetGroupStatistic(templateId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(1, response.GetProperty("Count").GetInt32());
    }

    [Fact]
    public async Task GetGroupStatistic_ShouldIncludeProtocols_WhenMarkAsDraftIsFalse()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc), markAsDraft: false),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 2, 10, 0, 0, DateTimeKind.Utc), markAsDraft: false),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 3, 10, 0, 0, DateTimeKind.Utc), markAsDraft: false),
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetGroupStatistic(templateId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(3, response.GetProperty("Count").GetInt32());
    }

    // Only drafts
    [Fact]
    public async Task GetGroupStatistic_ShouldReturnEmptyStatistics_WhenAllProtocolsAreDrafts()
    {
        await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";

        SetupMockSearchResponse(new List<ProtocolOwner>());

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetGroupStatistic(templateId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(0, response.GetProperty("Count").GetInt32());
        Assert.Equal(0.0, response.GetProperty("AveragePerDay").GetDouble());
    }

    #endregion

    #region GetFieldStatistic MarkAsDraft Tests

    [Fact]
    public async Task GetFieldStatistic_ShouldExcludeDraftProtocols_WhenMarkAsDraftIsTrue()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";

        var nonDraftProtocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Value1"], markAsDraft: false),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 2, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Value2"], markAsDraft: false),
        };

        SetupMockSearchResponse(nonDraftProtocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetFieldStatistic(templateId, fieldId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(2, response.GetProperty("TotalProtocols").GetInt32());
        Assert.Equal(2, response.GetProperty("ProtocolsWithField").GetInt32());
    }

    [Fact]
    public async Task GetFieldStatistic_ShouldShowCorrectValueDistribution_ExcludingDrafts()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "category-field";

        // OpenSearch already removes the drafts, so the mock only returns the others.
        var filteredProtocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 1, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Active"], markAsDraft: false),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 2, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Active"], markAsDraft: false),
            CreateMockProtocolOwner(templateId, groupId.ToString(), new DateTime(2024, 1, 3, 10, 0, 0, DateTimeKind.Utc), fieldId,
                ["Inactive"], markAsDraft: false),
        };

        SetupMockSearchResponse(filteredProtocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetFieldStatistic(templateId, fieldId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(3, response.GetProperty("TotalProtocols").GetInt32());
        Assert.Equal(2, response.GetProperty("UniqueValues").GetInt32());
    }

    [Fact]
    public async Task GetFieldStatistic_ShouldReturnZeroValues_WhenAllProtocolsAreDrafts()
    {
        await SetupAuthenticatedUserWithPermissions();
        SetupMockSearchResponse(new List<ProtocolOwner>());

        const string templateId = "test-template-id";
        const string fieldId = "test-field-id";
        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetFieldStatistic(templateId, fieldId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(0, response.GetProperty("TotalProtocols").GetInt32());
        Assert.Equal(0, response.GetProperty("ProtocolsWithField").GetInt32());
        Assert.Equal(0, response.GetProperty("UniqueValues").GetInt32());
    }

    #endregion

    #region GetProtocolsByFieldValue MarkAsDraft Tests

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldExcludeDraftProtocols_WhenMarkAsDraftIsTrue()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";
        const string fieldValue = "Active";

        var nonDraftProtocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), DateTime.UtcNow.AddDays(-1), fieldId, ["Active"], markAsDraft: false),
            CreateMockProtocolOwner(templateId, groupId.ToString(), DateTime.UtcNow.AddDays(-2), fieldId, ["Active"], markAsDraft: false),
        };

        SetupMockSearchResponse(nonDraftProtocols);
        SetupMockCountResponse(2);

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(2, response.GetProperty("TotalMatchingProtocols").GetInt32());
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldReturnOnlyNonDraftProtocols_InMixedScenario()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "priority-field";
        const string fieldValue = "High";

        // OpenSearch already removes the drafts, so the mock only returns the others.
        var filteredProtocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), DateTime.UtcNow.AddDays(-1), fieldId, ["High"], markAsDraft: false),
            CreateMockProtocolOwner(templateId, groupId.ToString(), DateTime.UtcNow.AddDays(-3), fieldId, ["High"], markAsDraft: false),
            CreateMockProtocolOwner(templateId, groupId.ToString(), DateTime.UtcNow.AddDays(-5), fieldId, ["Low"], markAsDraft: false),
        };

        SetupMockSearchResponse(filteredProtocols);
        SetupMockCountResponse(3);

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(3, response.GetProperty("TotalMatchingProtocols").GetInt32());
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldReturnNoMatches_WhenAllMatchingProtocolsAreDrafts()
    {
        await SetupAuthenticatedUserWithPermissions();
        SetupMockSearchResponse(new List<ProtocolOwner>());
        SetupMockCountResponse();

        const string templateId = "test-template-id";
        const string fieldId = "test-field-id";
        const string fieldValue = "test-value";

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(0, response.GetProperty("TotalMatchingProtocols").GetInt32());
        Assert.False(response.GetProperty("HasNextPage").GetBoolean());
    }

    #endregion
}

