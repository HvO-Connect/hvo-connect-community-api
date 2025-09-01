using System.Globalization;
using API.Data;
using Asp.Versioning;
using HVO.Domain;
using HVO.Domain.Data;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Minio;
using OpenSearch.Client;

namespace API.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/statistic")]
public class StatisticController : ControllerBase
{
    private readonly ILogger<StatisticController> _logger;
    private readonly IOpenSearchClient _osClient;
    private readonly ApplicationDbContext _dbContext;
    private readonly IMinioClient _minioClient;
    private readonly IMediator _mediator;

    public StatisticController(ILogger<StatisticController> logger, IOpenSearchClient osClient,
        ApplicationDbContext applicationDbContext, IMinioClient minioClient, IMediator mediator)
    {
        _logger = logger;
        _osClient = osClient;
        _dbContext = applicationDbContext;
        _minioClient = minioClient;
        _mediator = mediator;
    }

    [HttpGet, Route("{id}"), Authorize, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetGroupStatistic(string id, [FromQuery] string startTime,
        [FromQuery] string endTime)
    {
        var getLoggedInUserResult = await this.HttpContext.GetLoggedInUserAsync(_dbContext);

        if (!getLoggedInUserResult.IsSuccessful)
        {
            return getLoggedInUserResult.Error switch
            {
                ApiContextExtensions.ErrorCodes.NotFound => NotFound("User not found"),
                ApiContextExtensions.ErrorCodes.Unauthorized => NotFound("User not authorized"),
                ApiContextExtensions.ErrorCodes.ClaimMissing or ApiContextExtensions.ErrorCodes.InvalidClaim =>
                    Problem("Incorrect IdP-Configuration.", statusCode: 500),
                _ => Problem("Unknown error", statusCode: 500),
            };
        }

        var foundUser = getLoggedInUserResult.Value;

        var authorizedGroupIds = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            requiredGroupPermissions: new[] { PermissionIdentifiers.ReadStatistics }
        );

        if (!authorizedGroupIds.Any())
            return Forbid();

        var groupFilter = authorizedGroupIds.Select(g => g.ToString()).ToArray();

        var okStart = DateTimeOffset.TryParse(
            startTime,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var startDto
        );

        var okEnd = DateTimeOffset.TryParse(
            endTime,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var endDto
        );

        if (!okStart || !okEnd)
            return BadRequest("Invalid date format. Please use a valid date format.");

        var sameDay = startDto.Date == endDto.Date;
        var startDate = startDto.UtcDateTime;
        var endDate   = endDto.UtcDateTime;

        if (startDate > endDate)
            return BadRequest("Start date cannot be after end date.");

        var searchResponse = await _osClient.SearchAsync<ProtocolOwner>(s => s
                            .Index("protocols")
                            .Size(10000)
                            .Query(q => q
                                    .Bool(b => b
                                        .Filter(
                                            f => f.Term(t => t.Field(p => p.ProtocolModel.Id).Value(id)),
                                            f => f.DateRange(dr => dr
                                                .Field(p => p.ProtocolModel.date)
                                                .GreaterThanOrEquals(startDate)
                                                .LessThan(endDate.Date.AddDays(1))
                                            ),
                                            f => f.Terms(t => t
                                                .Field(p => p.groupID)
                                                .Terms(groupFilter)
                                            )
                                        )
                                    )
                                ), HttpContext.RequestAborted
        );

        if(!searchResponse.IsValid)
        {
            return Problem("Error while searching for protocols", statusCode: 500);
        }
        if(searchResponse.Documents.Count == 0)
        {
            return Ok(new
            {
                Count = 0,
                TemplateId = id,
                StartDate = startDate,
                EndDate = endDate,
                AveragePerDay = 0.0,
                AveragePerWeekday = new Dictionary<string, double>(StringComparer.Ordinal),
                AveragePerHourByWeekday = new Dictionary<string, Dictionary<int, double>>(StringComparer.Ordinal),
            });
        }
        var protocols = searchResponse.Documents.ToList();
        var totalCount = protocols.Count;

        // Berechne Durchschnitt pro Tag
        var totalDays = (endDate - startDate).Days + 1;
        var averagePerDay = totalDays > 0 ? (double)totalCount / totalDays : 0;

        // Berechne Durchschnitt pro Wochentag
        var weekdayGroups = protocols
            .GroupBy(p => p.ProtocolModel.date.DayOfWeek)
            .ToDictionary(g => g.Key, g => g.Count());

        var weekdayAverages = new Dictionary<DayOfWeek, double>();
        var weekdayOccurrences = new Dictionary<DayOfWeek, int>();

        // Zähle wie oft jeder Wochentag im Zeitraum vorkommt
        for (var date = startDate; date <= endDate; date = date.AddDays(1))
        {
            weekdayOccurrences[date.DayOfWeek] = weekdayOccurrences.GetValueOrDefault(date.DayOfWeek, 0) + 1;
        }

        // Berechne Durchschnitt pro Wochentag
        foreach (var dayOfWeek in Enum.GetValues<DayOfWeek>())
        {
            var count = weekdayGroups.GetValueOrDefault(dayOfWeek, 0);
            var occurrences = weekdayOccurrences.GetValueOrDefault(dayOfWeek, 0);
            weekdayAverages[dayOfWeek] = occurrences > 0 ? (double)count / occurrences : 0;
        }

        // Berechne Durchschnitt nach Tageszeit pro Wochentag
        var hourlyWeekdayAverages = new Dictionary<DayOfWeek, Dictionary<int, double>>();

        foreach (var dayOfWeek in Enum.GetValues<DayOfWeek>())
        {
            var dayProtocols = protocols.Where(p => p.ProtocolModel.date.DayOfWeek == dayOfWeek);
            var hourlyGroups = dayProtocols.GroupBy(p => p.ProtocolModel.date.Hour);

            var hourlyDict = new Dictionary<int, double>();
            var dayOccurrences = weekdayOccurrences.GetValueOrDefault(dayOfWeek, 0);

            for (var hour = 0; hour < 24; hour++)
            {
                var hourGroup = hourlyGroups.FirstOrDefault(g => g.Key == hour);
                var hourCount = hourGroup?.Count() ?? 0;
                hourlyDict[hour] = dayOccurrences > 0 ? (double)hourCount / dayOccurrences : 0;
            }

            hourlyWeekdayAverages[dayOfWeek] = hourlyDict;
        }

        var response = new
        {
            Count = totalCount,
            TemplateId = id,
            StartDate = startDate,
            EndDate = endDate,
            AveragePerDay = Math.Round(averagePerDay, 2),
            AveragePerWeekday = weekdayAverages.ToDictionary(
                kvp => kvp.Key.ToString(),
                kvp => Math.Round(kvp.Value, 2),
                StringComparer.Ordinal
            ),
            AveragePerHourByWeekday = hourlyWeekdayAverages.ToDictionary(
                kvp => kvp.Key.ToString(),
                kvp => kvp.Value.ToDictionary(
                    h => h.Key,
                    h => Math.Round(h.Value, 2)
                ),
                StringComparer.Ordinal
            ),
        };
        return Ok(response);
    }

    // : v1/statistic/{id}/details
    // Gibt alle Protokolle zurück, die zu einem bestimmten Template gehören und dort sich dabei in einem bestimmten Zeitraum liegen.

}
