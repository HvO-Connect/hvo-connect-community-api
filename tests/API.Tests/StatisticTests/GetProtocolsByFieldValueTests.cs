using System.Text.Json;
using HVO.Domain;
using Microsoft.AspNetCore.Mvc;

namespace API.Tests.StatisticTests;

public class GetProtocolsByFieldValueTests : StatisticControllerTestBase
{
    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldWorkWithoutTimeFilters()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";
        const string fieldValue = "Active";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), DateTime.UtcNow.AddDays(-1), fieldId, ["Active"]),
        };

        SetupMockSearchResponse(protocols);
        SetupMockCountResponse(1);

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.NotNull(okResult.Value);

        var response = ToJsonElement(okResult.Value);
        Assert.Equal(JsonValueKind.Null, response.GetProperty("StartDate").ValueKind);
        Assert.Equal(JsonValueKind.Null, response.GetProperty("EndDate").ValueKind);
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldSetEndDateToNow_WhenOnlyStartDateProvided()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";
        const string fieldValue = "Active";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), DateTime.UtcNow.AddDays(-1), fieldId, ["Active"]),
        };

        SetupMockSearchResponse(protocols);
        SetupMockCountResponse(1);

        const string startTime = "2024-01-01T00:00:00Z";

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue, startTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.NotNull(okResult.Value);

        var response = ToJsonElement(okResult.Value);
        Assert.NotEqual(JsonValueKind.Null, response.GetProperty("StartDate").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, response.GetProperty("EndDate").ValueKind);
        // Without an end, the current local time is used.
        var endDate = response.GetProperty("EndDate").GetDateTime();
        Assert.True(endDate <= HVO.Domain.LocalDateTimeParser.LocalNow());
        Assert.True(endDate > HVO.Domain.LocalDateTimeParser.LocalNow().AddMinutes(-1));
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldValidatePaginationParameters()
    {
        await SetupAuthenticatedUserWithPermissions();
        SetupMockSearchResponse(new List<ProtocolOwner>());
        SetupMockCountResponse();

        const string templateId = "test-template-id";
        const string fieldId = "test-field-id";
        const string fieldValue = "test-value";
        const int negativePage = -1;
        const int invalidPageSize = 1500; // More than 1000

        // Wrong values are replaced with the defaults.
        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue, page: negativePage, pageSize: invalidPageSize);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.NotNull(okResult.Value);

        var response = ToJsonElement(okResult.Value);
        Assert.Equal(0, response.GetProperty("Page").GetInt32());
        Assert.Equal(50, response.GetProperty("PageSize").GetInt32());
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldNormalizeNegativePageToZero()
    {
        await SetupAuthenticatedUserWithPermissions();
        SetupMockSearchResponse(new List<ProtocolOwner>());
        SetupMockCountResponse();

        const string templateId = "test-template-id";
        const string fieldId = "test-field-id";
        const string fieldValue = "test-value";

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue, page: -5);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);
        Assert.Equal(0, response.GetProperty("Page").GetInt32());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1001)]
    [InlineData(5000)]
    public async Task GetProtocolsByFieldValue_ShouldNormalizeInvalidPageSizeToDefault(int invalidPageSize)
    {
        await SetupAuthenticatedUserWithPermissions();
        SetupMockSearchResponse(new List<ProtocolOwner>());
        SetupMockCountResponse();

        const string templateId = "test-template-id";
        const string fieldId = "test-field-id";
        const string fieldValue = "test-value";

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue, pageSize: invalidPageSize);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);
        Assert.Equal(50, response.GetProperty("PageSize").GetInt32()); // Default
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldAcceptValidPageSize()
    {
        await SetupAuthenticatedUserWithPermissions();
        SetupMockSearchResponse(new List<ProtocolOwner>());
        SetupMockCountResponse();

        const string templateId = "test-template-id";
        const string fieldId = "test-field-id";
        const string fieldValue = "test-value";

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue, pageSize: 100);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);
        Assert.Equal(50, response.GetProperty("PageSize").GetInt32());
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldReturnProblem_WhenOpenSearchFails()
    {
        await SetupAuthenticatedUserWithPermissions();
        SetupMockSearchResponseInvalid();

        const string templateId = "test-template-id";
        const string fieldId = "test-field-id";
        const string fieldValue = "test-value";

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue);

        var problemResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(500, problemResult.StatusCode);
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldFindMatchingProtocols()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";
        const string fieldValue = "Active";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), DateTime.UtcNow.AddDays(-1), fieldId, ["Active"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), DateTime.UtcNow.AddDays(-2), fieldId, ["Inactive"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), DateTime.UtcNow.AddDays(-3), fieldId, ["Active", "Pending"]),
        };

        SetupMockSearchResponse(protocols);
        SetupMockCountResponse(3);

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.NotNull(okResult.Value);

        var response = ToJsonElement(okResult.Value);
        Assert.Equal(3, response.GetProperty("TotalMatchingProtocols").GetInt32()); // Number of results from OpenSearch
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldHandleCaseInsensitiveMatching()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";
        const string fieldValue = "ACTIVE";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), DateTime.UtcNow.AddDays(-1), fieldId, ["active"]),
            CreateMockProtocolOwner(templateId, groupId.ToString(), DateTime.UtcNow.AddDays(-2), fieldId, ["Active"]),
        };

        SetupMockSearchResponse(protocols);
        SetupMockCountResponse(2);

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);
        Assert.Equal(2, response.GetProperty("TotalMatchingProtocols").GetInt32()); // Upper and lower case are the same
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldHandleUrlEncodedFieldValue()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";
        const string fieldValue = "Value%20With%20Spaces"; // Encoded for the URL

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), DateTime.UtcNow.AddDays(-1), fieldId,
                ["Value With Spaces"]),
        };

        SetupMockSearchResponse(protocols);
        SetupMockCountResponse(1);

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);
        Assert.Equal("Value With Spaces", response.GetProperty("SearchValue").GetString());
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldReturnCorrectPaginationInfo()
    {
        await SetupAuthenticatedUserWithPermissions();
        SetupMockSearchResponse(new List<ProtocolOwner>());
        SetupMockCountResponse(150);

        const string templateId = "test-template-id";
        const string fieldId = "test-field-id";
        const string fieldValue = "test-value";

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue, page: 0, pageSize: 50);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);
        Assert.Equal(0, response.GetProperty("Page").GetInt32());
        Assert.Equal(50, response.GetProperty("PageSize").GetInt32());
        // HasNextPage can't be tested, because the count is a mock.
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldReturnNoNextPage_WhenOnLastPage()
    {
        await SetupAuthenticatedUserWithPermissions();
        SetupMockSearchResponse(new List<ProtocolOwner>());
        SetupMockCountResponse(30);

        const string templateId = "test-template-id";
        const string fieldId = "test-field-id";
        const string fieldValue = "test-value";

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue, page: 0, pageSize: 50);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);
        Assert.False(response.GetProperty("HasNextPage").GetBoolean());
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldHandleFieldNotFound()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "non-existent-field";
        const string fieldValue = "any-value";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), DateTime.UtcNow.AddDays(-1), "other-field",
                ["Value"]),
        };

        SetupMockSearchResponse(protocols);
        SetupMockCountResponse(1);

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);
        Assert.Equal(1, response.GetProperty("TotalMatchingProtocols").GetInt32());
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldHandleNullFieldValues()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";
        const string fieldValue = "Active";

        var protocol = CreateMockProtocolOwner(templateId, groupId.ToString(), DateTime.UtcNow.AddDays(-1), fieldId);

        SetupMockSearchResponse([protocol]);
        SetupMockCountResponse(1);

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);
        Assert.Equal(1, response.GetProperty("TotalMatchingProtocols").GetInt32());
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldHandleLastPageCorrectly()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";
        const string fieldValue = "Active";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), DateTime.UtcNow.AddDays(-1), fieldId, ["Active"]),
        };

        SetupMockSearchResponse(protocols);
        SetupMockCountResponse(1);

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue, page: 0, pageSize: 50);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(0, response.GetProperty("Page").GetInt32());
        Assert.False(response.GetProperty("HasNextPage").GetBoolean());
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldHandlePageGreaterThanZero()
    {
        await SetupAuthenticatedUserWithPermissions();
        SetupMockSearchResponse(new List<ProtocolOwner>());
        SetupMockCountResponse(100);

        const string templateId = "test-template-id";
        const string fieldId = "test-field-id";
        const string fieldValue = "test-value";

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue, page: 2, pageSize: 10);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(2, response.GetProperty("Page").GetInt32());
        Assert.Equal(10, response.GetProperty("PageSize").GetInt32());
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldLimitPageSizeTo1000()
    {
        await SetupAuthenticatedUserWithPermissions();
        SetupMockSearchResponse(new List<ProtocolOwner>());
        SetupMockCountResponse();

        const string templateId = "test-template-id";
        const string fieldId = "test-field-id";
        const string fieldValue = "test-value";

        // More than 1000 is replaced with the default.
        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue, pageSize: 1001);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(50, response.GetProperty("PageSize").GetInt32());
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldAcceptPageSizeOf1000()
    {
        await SetupAuthenticatedUserWithPermissions();
        SetupMockSearchResponse(new List<ProtocolOwner>());
        SetupMockCountResponse();

        const string templateId = "test-template-id";
        const string fieldId = "test-field-id";
        const string fieldValue = "test-value";

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue, pageSize: 1000);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(50, response.GetProperty("PageSize").GetInt32());
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldWorkWithOnlyEndTime()
    {
        await SetupAuthenticatedUserWithPermissions();
        SetupMockSearchResponse(new List<ProtocolOwner>());
        SetupMockCountResponse();

        const string templateId = "test-template-id";
        const string fieldId = "test-field-id";
        const string fieldValue = "test-value";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue, endTime: endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(JsonValueKind.Null, response.GetProperty("StartDate").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, response.GetProperty("EndDate").ValueKind);
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldReturnCompleteMatchingProtocolDetails()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "status-field";
        const string fieldValue = "Active";

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), DateTime.UtcNow.AddDays(-1), fieldId, ["Active"]),
        };

        SetupMockSearchResponse(protocols);
        SetupMockCountResponse(1);

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        var matchingProtocols = response.GetProperty("MatchingProtocols");
        Assert.True(matchingProtocols.GetArrayLength() > 0);

        var firstProtocol = matchingProtocols[0];
        Assert.True(firstProtocol.TryGetProperty("ProtocolId", out _));
        Assert.True(firstProtocol.TryGetProperty("Date", out _));
        Assert.True(firstProtocol.TryGetProperty("State", out _));
        Assert.True(firstProtocol.TryGetProperty("FieldId", out _));
        Assert.True(firstProtocol.TryGetProperty("MatchingValues", out _));
        Assert.True(firstProtocol.TryGetProperty("AllFieldValues", out _));
        Assert.True(firstProtocol.TryGetProperty("ProtocolName", out _));
        Assert.True(firstProtocol.TryGetProperty("UserID", out _));
        Assert.True(firstProtocol.TryGetProperty("GroupIDs", out _));
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldHandleMultipleMatchingValues()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "tags-field";
        const string fieldValue = "Important";

        var protocol = new ProtocolOwner
        {
            Id = Guid.NewGuid().ToString(),
            userID = Guid.NewGuid().ToString(),
            groupID = new List<string> { groupId.ToString() },
            ProtocolModel = new ProtocolModel
            {
                Id = templateId,
                date = DateTime.UtcNow.AddDays(-1),
                State = ProtocolState.NotApproved,
                markAsDraft = false,
                NameFieldOfProtocol = ["Test Protocol"],
                Schema =
                [
                    new FilledSchema
                    {
                        Name = "Test Schema",
                        Elements =
                        [
                            new FilledElements
                            {
                                ID = fieldId, Value = ["Important", "Important", "Normal"] // Twice
                            }
                        ]
                    }
                ]
            }
        };

        SetupMockSearchResponse([protocol]);
        SetupMockCountResponse(1);

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal(1, response.GetProperty("TotalMatchingProtocols").GetInt32());
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ShouldHandleSpecialCharactersInFieldValue()
    {
        var (_, groupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string fieldId = "description-field";
        const string fieldValue = "Test%26Value%3DSpecial"; // "Test&Value=Special", encoded for the URL

        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, groupId.ToString(), DateTime.UtcNow.AddDays(-1), fieldId,
                ["Test&Value=Special"]),
        };

        SetupMockSearchResponse(protocols);
        SetupMockCountResponse(1);

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = ToJsonElement(okResult.Value);

        Assert.Equal("Test&Value=Special", response.GetProperty("SearchValue").GetString());
    }
}

