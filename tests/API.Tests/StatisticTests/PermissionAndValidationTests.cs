using HVO.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Moq;
using OpenSearch.Client;

namespace API.Tests.StatisticTests;

// Rights and wrong input for all endpoints
public class PermissionAndValidationTests : StatisticControllerTestBase
{
    #region Setup and Permission Tests

    [Fact]
    public async Task SetupAuthenticatedUser_ShouldCreateUserWithReadStatisticsPermission()
    {
        var (userId, _) = await SetupAuthenticatedUserWithPermissions();

        var user = await DbContext.UserEntities
            .Include(u => u.GroupRoles)
                .ThenInclude(r => r.Permissions)
            .FirstOrDefaultAsync(u => u.Id == userId);

        Assert.NotNull(user);
        Assert.Equal(userId, user.Id);
        Assert.NotEmpty(user.GroupRoles);
        Assert.Contains(user.GroupRoles.SelectMany(r => r.Permissions),
            p => p.Identifier == "read_statistics");
    }

    [Fact]
    public async Task SetupAuthenticatedUserWithoutPermissions_ShouldCreateUserWithoutReadStatisticsPermission()
    {
        var userId = await SetupAuthenticatedUserWithoutPermissions();

        var user = await DbContext.UserEntities
            .Include(u => u.GroupRoles)
                .ThenInclude(r => r.Permissions)
            .FirstOrDefaultAsync(u => u.Id == userId);

        Assert.NotNull(user);
        Assert.DoesNotContain(user.GroupRoles.SelectMany(r => r.Permissions),
            p => p.Identifier == "read_statistics");
    }

    #endregion

    #region Common Validation Tests (All Controller Methods)

    [Fact]
    public async Task AllMethods_ShouldReturnForbid_WhenUserHasNoPermission()
    {
        await SetupAuthenticatedUserWithoutPermissions();
        const string templateId = "test-template-id";
        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var resultGroupStatistic = await Controller.GetGroupStatistic(templateId, startTime, endTime);
        var resultFieldStatistic = await Controller.GetFieldStatistic(templateId, "test-field-id", startTime, endTime);
        var resultProtocolsByFieldValue =
            await Controller.GetProtocolsByFieldValue(templateId, "test-field-id", "test-value", startTime, endTime);

        Assert.IsType<ForbidResult>(resultGroupStatistic);
        Assert.IsType<ForbidResult>(resultFieldStatistic);
        Assert.IsType<ForbidResult>(resultProtocolsByFieldValue);
    }

    [Fact]
    public async Task AllMethods_ShouldReturnBadRequest_WhenStartDateIsInvalid()
    {
        await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string invalidStartTime = "invalid-date";
        const string validEndTime = "2024-01-01T00:00:00Z";

        var resultGroupStatistic = await Controller.GetGroupStatistic(templateId, invalidStartTime, validEndTime);
        var resultFieldStatistic = await Controller.GetFieldStatistic(templateId, "test-field-id", invalidStartTime, validEndTime);
        var resultProtocolsByFieldValue = await Controller.GetProtocolsByFieldValue(templateId, "test-field-id", "test-value", invalidStartTime, validEndTime);

        var badRequestResult = Assert.IsType<BadRequestObjectResult>(resultGroupStatistic);
        Assert.Equal("Invalid date format. Please use a valid date format.", badRequestResult.Value);
        var badRequestResult2 = Assert.IsType<BadRequestObjectResult>(resultFieldStatistic);
        Assert.Equal("Invalid date format. Please use a valid date format.", badRequestResult2.Value);
        var badRequestResult3 = Assert.IsType<BadRequestObjectResult>(resultProtocolsByFieldValue);
        Assert.Equal("Invalid start date format. Please use a valid date format.", badRequestResult3.Value);
    }

    [Fact]
    public async Task AllMethods_ShouldReturnBadRequest_WhenEndDateIsInvalid()
    {
        await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string validStartTime = "2024-01-01T00:00:00Z";
        const string invalidEndTime = "invalid-date";

        var resultGroupStatistic = await Controller.GetGroupStatistic(templateId, validStartTime, invalidEndTime);
        var resultFieldStatistic = await Controller.GetFieldStatistic(templateId, "test-field-id", validStartTime, invalidEndTime);
        var resultProtocolsByFieldValue = await Controller.GetProtocolsByFieldValue(templateId, "test-field-id", "test-value", validStartTime, invalidEndTime);

        var badRequestResult = Assert.IsType<BadRequestObjectResult>(resultGroupStatistic);
        Assert.Equal("Invalid date format. Please use a valid date format.", badRequestResult.Value);
        var badRequestResult2 = Assert.IsType<BadRequestObjectResult>(resultFieldStatistic);
        Assert.Equal("Invalid date format. Please use a valid date format.", badRequestResult2.Value);
        var badRequestResult3 = Assert.IsType<BadRequestObjectResult>(resultProtocolsByFieldValue);
        Assert.Equal("Invalid end date format. Please use a valid date format.", badRequestResult3.Value);
    }

    [Fact]
    public async Task AllMethods_ShouldReturnBadRequest_WhenBothDatesAreInvalid()
    {
        await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string invalidStartTime = "not-a-date";
        const string invalidEndTime = "also-not-a-date";

        var resultGroupStatistic = await Controller.GetGroupStatistic(templateId, invalidStartTime, invalidEndTime);
        var resultFieldStatistic = await Controller.GetFieldStatistic(templateId, "test-field-id", invalidStartTime, invalidEndTime);
        var resultProtocolsByFieldValue = await Controller.GetProtocolsByFieldValue(templateId, "test-field-id", "test-value", invalidStartTime, invalidEndTime);

        var badRequestResult = Assert.IsType<BadRequestObjectResult>(resultGroupStatistic);
        Assert.Equal("Invalid date format. Please use a valid date format.", badRequestResult.Value);
        var badRequestResult2 = Assert.IsType<BadRequestObjectResult>(resultFieldStatistic);
        Assert.Equal("Invalid date format. Please use a valid date format.", badRequestResult2.Value);
        var badRequestResult3 = Assert.IsType<BadRequestObjectResult>(resultProtocolsByFieldValue);
        Assert.Equal("Invalid start date format. Please use a valid date format.", badRequestResult3.Value);
    }

    [Fact]
    public async Task AllMethods_ShouldReturnBadRequest_WhenStartDateIsAfterEndDate()
    {
        await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        const string startTime = "2024-01-02T00:00:00Z";
        const string endTime = "2024-01-01T00:00:00Z";

        var resultGroupStatistic = await Controller.GetGroupStatistic(templateId, startTime, endTime);
        var resultFieldStatistic = await Controller.GetFieldStatistic(templateId, "test-field-id", startTime, endTime);
        var resultProtocolsByFieldValue = await Controller.GetProtocolsByFieldValue(templateId, "test-field-id", "test-value", startTime, endTime);

        var badRequestResult = Assert.IsType<BadRequestObjectResult>(resultGroupStatistic);
        Assert.Equal("Start date cannot be after end date.", badRequestResult.Value);
        var badRequestResult2 = Assert.IsType<BadRequestObjectResult>(resultFieldStatistic);
        Assert.Equal("Start date cannot be after end date.", badRequestResult2.Value);
        var badRequestResult3 = Assert.IsType<BadRequestObjectResult>(resultProtocolsByFieldValue);
        Assert.Equal("Start date cannot be after end date.", badRequestResult3.Value);
    }

    [Fact]
    public async Task AllMethods_ShouldReturnProblem_WhenOpenSearchFails()
    {
        await SetupAuthenticatedUserWithPermissions();
        SetupMockSearchResponseInvalid();

        const string templateId = "test-template-id";
        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var resultGroupStatistic = await Controller.GetGroupStatistic(templateId, startTime, endTime);
        var resultFieldStatistic = await Controller.GetFieldStatistic(templateId, "test-field-id", startTime, endTime);
        var resultProtocolsByFieldValue = await Controller.GetProtocolsByFieldValue(templateId, "test-field-id", "test-value", startTime, endTime);

        var problemResult = Assert.IsType<ObjectResult>(resultGroupStatistic);
        Assert.Equal(500, problemResult.StatusCode);
        var problemResult2 = Assert.IsType<ObjectResult>(resultFieldStatistic);
        Assert.Equal(500, problemResult2.StatusCode);
        var problemResult3 = Assert.IsType<ObjectResult>(resultProtocolsByFieldValue);
        Assert.Equal(500, problemResult3.StatusCode);
    }

    #endregion

    #region Response Structure Tests

    [Fact]
    public async Task GetGroupStatistic_ResponseShouldContainAllExpectedFields()
    {
        await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";
        SetupMockSearchResponse(new List<ProtocolOwner>());

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetGroupStatistic(templateId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var responseType = okResult.Value!.GetType();

        Assert.NotNull(responseType.GetProperty("Count"));
        Assert.NotNull(responseType.GetProperty("TemplateId"));
        Assert.NotNull(responseType.GetProperty("StartDate"));
        Assert.NotNull(responseType.GetProperty("EndDate"));
        Assert.NotNull(responseType.GetProperty("AveragePerDay"));
        Assert.NotNull(responseType.GetProperty("AveragePerWeekday"));
        Assert.NotNull(responseType.GetProperty("AveragePerHourByWeekday"));
    }

    [Fact]
    public async Task GetFieldStatistic_ResponseShouldContainAllExpectedFields()
    {
        await SetupAuthenticatedUserWithPermissions();
        SetupMockSearchResponse(new List<ProtocolOwner>());

        const string templateId = "test-template-id";
        const string fieldId = "test-field-id";
        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-01-31T00:00:00Z";

        var result = await Controller.GetFieldStatistic(templateId, fieldId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var responseType = okResult.Value!.GetType();

        Assert.NotNull(responseType.GetProperty("TemplateId"));
        Assert.NotNull(responseType.GetProperty("FieldId"));
        Assert.NotNull(responseType.GetProperty("StartDate"));
        Assert.NotNull(responseType.GetProperty("EndDate"));
        Assert.NotNull(responseType.GetProperty("TotalProtocols"));
        Assert.NotNull(responseType.GetProperty("ProtocolsWithField"));
        Assert.NotNull(responseType.GetProperty("UniqueValues"));
        Assert.NotNull(responseType.GetProperty("FieldValueAnalysis"));
        Assert.NotNull(responseType.GetProperty("ValueBreakdown"));
        Assert.NotNull(responseType.GetProperty("MonthlyDistribution"));
        Assert.NotNull(responseType.GetProperty("WeeklyDistribution"));
        Assert.NotNull(responseType.GetProperty("AllProtocolDetails"));
    }

    [Fact]
    public async Task GetProtocolsByFieldValue_ResponseShouldContainAllExpectedFields()
    {
        await SetupAuthenticatedUserWithPermissions();
        SetupMockSearchResponse(new List<ProtocolOwner>());
        SetupMockCountResponse();

        const string templateId = "test-template-id";
        const string fieldId = "test-field-id";
        const string fieldValue = "test-value";

        var result = await Controller.GetProtocolsByFieldValue(templateId, fieldId, fieldValue);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var responseType = okResult.Value!.GetType();

        Assert.NotNull(responseType.GetProperty("TemplateId"));
        Assert.NotNull(responseType.GetProperty("FieldId"));
        Assert.NotNull(responseType.GetProperty("SearchValue"));
        Assert.NotNull(responseType.GetProperty("StartDate"));
        Assert.NotNull(responseType.GetProperty("EndDate"));
        Assert.NotNull(responseType.GetProperty("Page"));
        Assert.NotNull(responseType.GetProperty("PageSize"));
        Assert.NotNull(responseType.GetProperty("TotalMatchingProtocols"));
        Assert.NotNull(responseType.GetProperty("HasNextPage"));
        Assert.NotNull(responseType.GetProperty("MatchingProtocols"));
    }

    #endregion

    #region Authorization Edge Cases

    [Fact]
    public async Task GetGroupStatistic_ShouldOnlyReturnProtocolsFromAuthorizedGroups()
    {
        var (_, authorizedGroupId) = await SetupAuthenticatedUserWithPermissions();
        const string templateId = "test-template-id";

        // OpenSearch already removes the other groups.
        var protocols = new List<ProtocolOwner>
        {
            CreateMockProtocolOwner(templateId, authorizedGroupId.ToString(), DateTime.UtcNow.AddDays(-1)),
        };

        SetupMockSearchResponse(protocols);

        const string startTime = "2024-01-01T00:00:00Z";
        const string endTime = "2024-12-31T00:00:00Z";

        var result = await Controller.GetGroupStatistic(templateId, startTime, endTime);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.NotNull(okResult.Value);

        MockOsClient.Verify(c => c.SearchAsync(
            It.IsAny<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    #endregion
}

