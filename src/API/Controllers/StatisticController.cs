using System.Globalization;
using API.Data;
using API.Filters;
using Asp.Versioning;
using HVO.Domain;
using HVO.Fields;
using HVO.Domain.Data;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Minio;
using OpenSearch.Client;
using OpenSearch.Net;
using System.Text.Json;

namespace API.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/statistic")]
[EncryptedRequest(Required = true)]
public partial class StatisticController : ControllerBase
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

    // GET v1/statistic/odometer?templateId=...&vehicle=...&startTime=...&endTime=...
    [HttpGet, Route("odometer"), Authorize]
    public async Task<IActionResult> GetOdometerStatistics([FromQuery] string templateId, [FromQuery] string vehicle,
        [FromQuery] string startTime, [FromQuery] string endTime, [FromQuery] bool onlyOwnGroup = false)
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

        if (string.IsNullOrWhiteSpace(templateId) || string.IsNullOrWhiteSpace(vehicle) || string.IsNullOrWhiteSpace(startTime) || string.IsNullOrWhiteSpace(endTime))
            return BadRequest("templateId, vehicle, startTime and endTime are required");

        // Local time, like the dates of the protocols
        var okStart = LocalDateTimeParser.TryParseDateTimeLenient(startTime, out var startDate);
        var okEnd = LocalDateTimeParser.TryParseDateTimeLenient(endTime, out var endDate);
        if (!okStart || !okEnd) return BadRequest("Invalid date format. Use ISO dates.");

        if (startDate > endDate) return BadRequest("startTime must be <= endTime");

        var computeGroup = ComputeFinalGroupFilter(foundUser, onlyOwnGroup);
        if (!computeGroup.Success)
            return computeGroup.ErrorResult!;

        try
        {
            var tplResp = await _osClient.SearchAsync<Dictionary<string, object>>(s => s
                .Index("templates")
                .Size(1)
                .Query(q => q.Ids(i => i.Values(templateId)))
            , HttpContext.RequestAborted);

            if (tplResp == null || !tplResp.IsValid || tplResp.Hits.Count == 0)
                return NotFound("Template not found");

            var tplSource = tplResp.Hits.First().Source;
            string? odometerElementId = null;
            try
            {
                var tplGet = await _osClient.GetAsync<TemplateOwner>(templateId, g => g.Index("templates"), HttpContext.RequestAborted);
                if (tplGet == null || !tplGet.Found || tplGet.Source == null)
                    return NotFound("Template not found");

                var tm = tplGet.Source.templateModel;
                if (tm == null || tm.Schema == null)
                    return NotFound("Odometer field not found");

                foreach (var s in tm.Schema)
                {
                    if (s?.Elements == null) continue;
                    foreach (var e in s.Elements)
                    {
                        if (e == null) continue;
                        if (!string.Equals(e.Type, "Odometer", StringComparison.OrdinalIgnoreCase)) continue;

                        // The vehicle must be one of the options.
                        if (e.Options != null && e.Options.Any())
                        {
                            var match = e.Options.Any(o => string.Equals(o?.Trim(), vehicle.Trim(), StringComparison.OrdinalIgnoreCase));
                            if (!match) continue;
                        }

                        if (!string.IsNullOrWhiteSpace(e.ID))
                        {
                            odometerElementId = e.ID;
                            break;
                        }
                    }
                    if (odometerElementId != null) break;
                }
            }
            catch { /* Tried again below. */ }

            if (odometerElementId == null)
            {
                return NotFound("Odometer field not found");
            }

            var decodedVehicle = Uri.UnescapeDataString(vehicle ?? string.Empty).Trim();

            // The current value is stored separately for each vehicle.
            int? currentKm = null;
            try
            {
                        var vehicleForId = API.Helpers.IdEscaper.EscapeForId(decodedVehicle);
                if (!string.IsNullOrWhiteSpace(vehicleForId) && odometerElementId != null)
                {
                    var docId = $"{templateId}-{odometerElementId}-{vehicleForId}";
                    var getResp = await _osClient.GetAsync<Dictionary<string, object>>(docId, g => g.Index("odometerendvalues"), HttpContext.RequestAborted);
                    if (getResp != null && getResp.Found && getResp.Source != null)
                    {
                        if (getResp.Source.TryGetValue("End", out var endObj) || getResp.Source.TryGetValue("end", out endObj))
                        {
                            var endStr = endObj?.ToString();
                            if (endStr != null && TryParseKmInt(endStr, out var parsedKmInt))
                            {
                                currentKm = parsedKmInt;
                            }
                        }
                    }
                }
            }
            catch { /* The current value stays empty. */ }

            var protoResp = await _osClient.SearchAsync<ProtocolOwner>(s => s
                .Index("protocols")
                .Size(10000)
                .Source(src => src.Includes(i => i
                    .Field(f => f.ProtocolModel.Schema)
                    .Field(f => f.ProtocolModel.date)
                ))
                .Query(q => q.Bool(b => b.Filter(
                    f => f.Term(t => t.Field(p => p.ProtocolModel.Id).Value(templateId)),
                    f => f.DateRange(dr => dr.Field(p => p.ProtocolModel.date).GreaterThanOrEquals(startDate).LessThan(endDate.Date.AddDays(1)))
                )))
            , HttpContext.RequestAborted);

            if (protoResp == null || !protoResp.IsValid)
                return Problem("Error while searching protocols", statusCode: 500);

            int totalKm = 0;

            // Adds up the driven distance of the vehicle.
            foreach (var p in protoResp.Documents)
            {
                var odEl = p.ProtocolModel.Schema
                    .SelectMany(s => s.Elements ?? new List<FilledElements>())
                    .FirstOrDefault(e => string.Equals(e.ID, odometerElementId, StringComparison.OrdinalIgnoreCase));

                if (odEl == null) continue;

                var values = odEl.Value?.Where(v => !string.IsNullOrWhiteSpace(v)).Cast<string>().ToList() ?? new List<string>();

                var parsed = new List<ValueClass>();
                foreach (var vs in values)
                {
                    try { var lv = JsonSerializer.Deserialize<ValueClass>(vs); if (lv != null) parsed.Add(lv); } catch { }
                }

                if (!parsed.Any()) continue;

                var buckets = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (var v in parsed)
                {
                    if (string.IsNullOrWhiteSpace(v.Type))
                    {
                        continue;
                    }
                    var key = v.Type;
                    if (!buckets.TryGetValue(key, out var list))
                    {
                        list = new List<string>();
                        buckets[key] = list;
                    }
                    list.Add(v.Value ?? string.Empty);
                }

                if (!buckets.TryGetValue("Vehicle", out var vehicleValues)) continue;
                buckets.TryGetValue("Start", out var startValues);
                buckets.TryGetValue("End", out var endValues);

                for (int i = 0; i < vehicleValues.Count; i++)
                {
                    if (string.Equals(vehicleValues[i].Trim(), decodedVehicle.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        var sVal = startValues != null && i < startValues.Count ? startValues[i] : null;
                        var eVal = endValues != null && i < endValues.Count ? endValues[i] : null;
                        if (TryParseKmInt(sVal, out var sKm) && TryParseKmInt(eVal, out var eKm))
                        {
                            int diff = eKm - sKm;
                            if (diff > 0) totalKm += diff;
                        }
                    }
                }
            }


            // Average number of months
            var totalDaysInRange = (endDate - startDate).TotalDays + 1;
            const double AverageDaysPerMonth = 30.436875; // Average month
            var monthsCount = Math.Max(1.0, totalDaysInRange / AverageDaysPerMonth);
            var averagePerMonth = Math.Round((double)totalKm / monthsCount, 2);

            var result = new
            {
                TemplateId = templateId,
                Vehicle = vehicle,
                CurrentKm = currentKm,
                TotalKm = totalKm,
                Months = Math.Round(monthsCount, 2),
                AveragePerMonth = averagePerMonth
            };

            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error computing odometer statistics for {TemplateId} / {Vehicle}", templateId, vehicle);
            return Problem("Error while computing odometer statistics", statusCode: 500);
        }
    }

    private static bool TryParseKmInt(string? s, out int value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(s)) return false;
        var cleaned = s.Trim().Replace(',', '.');
        if (int.TryParse(cleaned, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i))
        {
            value = i;
            return true;
        }
        if (double.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var d))
        {
            value = (int)Math.Round(d);
            return true;
        }
        return false;
    }



    // Basic statistic of a template
    [HttpGet, Route("{id}"), Authorize, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetGroupStatistic(string id, [FromQuery] string startTime,
        [FromQuery] string endTime, [FromQuery] bool onlyOwnGroup = false)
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

        var computeGroup = ComputeFinalGroupFilter(foundUser, onlyOwnGroup);
        if (!computeGroup.Success)
            return computeGroup.ErrorResult!;
        var groupFilter = computeGroup.GroupFilter;

        // Local time, like the dates of the protocols
        var okStart = LocalDateTimeParser.TryParseDateTimeLenient(startTime, out var startDate);
        var okEnd = LocalDateTimeParser.TryParseDateTimeLenient(endTime, out var endDate);

        if (!okStart || !okEnd)
            return BadRequest("Invalid date format. Please use a valid date format.");

        var sameDay = startDate.Date == endDate.Date;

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
                                            ),
                                            // No drafts
                                            f => f.Bool(b => b
                                                .Should(
                                                    s => s.Bool(bb => bb.MustNot(mn => mn.Exists(e => e.Field(p => p.ProtocolModel.markAsDraft)))),
                                                    s => s.Term(t => t.Field(p => p.ProtocolModel.markAsDraft).Value(false))
                                                )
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

        var totalDays = (endDate - startDate).Days + 1;
        var averagePerDay = totalDays > 0 ? (double)totalCount / totalDays : 0;

        var weekdayGroups = protocols
            .GroupBy(p => p.ProtocolModel.date.DayOfWeek)
            .ToDictionary(g => g.Key, g => g.Count());

        var weekdayAverages = new Dictionary<DayOfWeek, double>();
        var weekdayOccurrences = new Dictionary<DayOfWeek, int>();

        // Counts how often each weekday is in the range.
        for (var date = startDate; date <= endDate; date = date.AddDays(1))
        {
            weekdayOccurrences[date.DayOfWeek] = weekdayOccurrences.GetValueOrDefault(date.DayOfWeek, 0) + 1;
        }

        foreach (var dayOfWeek in Enum.GetValues<DayOfWeek>())
        {
            var count = weekdayGroups.GetValueOrDefault(dayOfWeek, 0);
            var occurrences = weekdayOccurrences.GetValueOrDefault(dayOfWeek, 0);
            weekdayAverages[dayOfWeek] = occurrences > 0 ? (double)count / occurrences : 0;
        }

        // Average for each hour of a weekday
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

    // GET v1/statistic/{id}/field/{fieldId}
    [HttpGet, Route("{id}/field/{fieldId}"), Authorize, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetFieldStatistic(string id, string fieldId, [FromQuery] string startTime,
        [FromQuery] string endTime, [FromQuery] bool onlyOwnGroup = false)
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

        var computeGroup = ComputeFinalGroupFilter(foundUser, onlyOwnGroup);
        if (!computeGroup.Success)
            return computeGroup.ErrorResult!;
        var groupFilter = computeGroup.GroupFilter;

        // Local time, like the dates of the protocols
        var okStart = LocalDateTimeParser.TryParseDateTimeLenient(startTime, out var startDate);
        var okEnd = LocalDateTimeParser.TryParseDateTimeLenient(endTime, out var endDate);

        if (!okStart || !okEnd)
            return BadRequest("Invalid date format. Please use a valid date format.");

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
                        ),
                        // No drafts
                        f => f.Bool(b => b
                            .Should(
                                s => s.Bool(bb => bb.MustNot(mn => mn.Exists(e => e.Field(p => p.ProtocolModel.markAsDraft)))),
                                s => s.Term(t => t.Field(p => p.ProtocolModel.markAsDraft).Value(false))
                            )
                        )
                    )
                )
            ), HttpContext.RequestAborted
        );

        if (!searchResponse.IsValid)
        {
            return Problem("Error while searching for protocols", statusCode: 500);
        }

        var protocols = searchResponse.Documents.ToList();

        // Collects the values of the field and the protocols of each value.
        var fieldValues = new List<string>();
        var protocolDetails = new List<object>();
        var valueToProtocolsMapping = new Dictionary<string, List<object>>(StringComparer.OrdinalIgnoreCase);

        foreach (var protocol in protocols)
        {
            var fieldElement = protocol.ProtocolModel.Schema
                .SelectMany(schema => schema.Elements)
                .FirstOrDefault(element => string.Equals(element.ID, fieldId, StringComparison.OrdinalIgnoreCase));

            if (fieldElement != null)
            {
                var values = fieldElement.Value?.Where(v => !string.IsNullOrWhiteSpace(v)).Cast<string>().ToList() ?? new List<string>();

                var protocolDetail = new
                {
                    ProtocolId = protocol.Id,
                    Date = protocol.ProtocolModel.date,
                    State = protocol.ProtocolModel.State.ToString(),
                    FieldValues = values,
                    ProtocolName = string.Join("-", protocol.ProtocolModel.NameFieldOfProtocol ?? new List<string>()),
                    UserID = protocol.userID,
                    GroupIDs = protocol.groupID?.ToList() ?? new List<string>()
                };

                protocolDetails.Add(protocolDetail);
                fieldValues.AddRange(values);

                foreach (var value in values)
                {
                    var normalizedValue = value.Trim();
                    if (!valueToProtocolsMapping.ContainsKey(normalizedValue))
                    {
                        valueToProtocolsMapping[normalizedValue] = new List<object>();
                    }
                    valueToProtocolsMapping[normalizedValue].Add(protocolDetail);
                }

                // Protocols without a value
                if (!values.Any())
                {
                    const string emptyKey = "Empty";
                    if (!valueToProtocolsMapping.ContainsKey(emptyKey))
                    {
                        valueToProtocolsMapping[emptyKey] = new List<object>();
                    }
                    valueToProtocolsMapping[emptyKey].Add(protocolDetail);
                }
            }
        }

        var valueAnalysis = fieldValues
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .GroupBy(v => v.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        var protocolsWithEmptyValues = protocols.Count(p =>
        {
            var fieldElement = p.ProtocolModel.Schema
                .SelectMany(schema => schema.Elements)
                .FirstOrDefault(element => string.Equals(element.ID, fieldId, StringComparison.OrdinalIgnoreCase));
            return fieldElement?.Value == null || !fieldElement.Value.Any(v => !string.IsNullOrWhiteSpace(v));
        });

        if (protocolsWithEmptyValues > 0)
        {
            valueAnalysis["Empty"] = protocolsWithEmptyValues;
        }

        var valueBreakdown = valueToProtocolsMapping
            .OrderByDescending(kvp => kvp.Value.Count)
            .ToDictionary(
                kvp => kvp.Key,
                kvp => new
                {
                    Count = kvp.Value.Count,
                    Protocols = kvp.Value.OrderByDescending(p => ((dynamic)p).Date).ToList()
                },
                StringComparer.OrdinalIgnoreCase
            );

        var monthlyDistribution = protocolDetails
            .GroupBy(p => ((dynamic)p).Date.ToString("yyyy-MM"))
            .ToDictionary(g => (string)g.Key, g => g.Count(), StringComparer.Ordinal);

        var weeklyDistribution = protocolDetails
            .GroupBy(p => {
                var date = (DateTime)((dynamic)p).Date;
                var startOfWeek = date.AddDays(-(int)date.DayOfWeek);
                return startOfWeek.ToString("yyyy-MM-dd");
            })
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        var response = new
        {
            TemplateId = id,
            FieldId = fieldId,
            StartDate = startDate,
            EndDate = endDate,
            TotalProtocols = protocols.Count,
            ProtocolsWithField = protocolDetails.Count,
            UniqueValues = valueAnalysis.Count,
            FieldValueAnalysis = valueAnalysis.OrderByDescending(kvp => kvp.Value).ToDictionary(kvp => kvp.Key, kvp => kvp.Value),
            ValueBreakdown = valueBreakdown,
            MonthlyDistribution = monthlyDistribution.OrderBy(kvp => kvp.Key).ToDictionary(kvp => kvp.Key, kvp => kvp.Value),
            WeeklyDistribution = weeklyDistribution.OrderBy(kvp => kvp.Key).ToDictionary(kvp => kvp.Key, kvp => kvp.Value),
            AllProtocolDetails = protocolDetails.OrderByDescending(p => ((dynamic)p).Date)
        };

        return Ok(response);
    }

    // GET v1/statistic/{id}/field/{fieldId}/value/{fieldValue}
    [HttpGet, Route("{id}/field/{fieldId}/value/{fieldValue}"), Authorize, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetProtocolsByFieldValue(string id, string fieldId, string fieldValue,
        [FromQuery] string? startTime = null, [FromQuery] string? endTime = null, [FromQuery] bool onlyOwnGroup = false, [FromQuery] int page = 0, [FromQuery] int pageSize = 50)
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

        var computeGroup = ComputeFinalGroupFilter(foundUser, onlyOwnGroup);
        if (!computeGroup.Success)
            return computeGroup.ErrorResult!;
        var groupFilter = computeGroup.GroupFilter;

        DateTime? startDate = null;
        DateTime? endDate = null;

        if (!string.IsNullOrEmpty(startTime))
        {
            // Local time, like the dates of the protocols
            if (!LocalDateTimeParser.TryParseDateTimeLenient(startTime, out var parsedStart))
                return BadRequest("Invalid start date format. Please use a valid date format.");
            startDate = parsedStart;
        }

        if (!string.IsNullOrEmpty(endTime))
        {
            if (!LocalDateTimeParser.TryParseDateTimeLenient(endTime, out var parsedEnd))
                return BadRequest("Invalid end date format. Please use a valid date format.");
            endDate = parsedEnd;
        }

        // Without an end, the range goes up to now in local time.
        if (startDate.HasValue && !endDate.HasValue)
        {
            endDate = LocalDateTimeParser.LocalNow();
        }

        if (startDate.HasValue && endDate.HasValue && startDate > endDate)
            return BadRequest("Start date cannot be after end date.");

        // At most 50 per request
        if (page < 0) page = 0;
        if (pageSize is <= 0 or > 50) pageSize = 50;

        var filterQueries = new List<QueryContainer>
        {
            new TermQuery { Field = Infer.Field<ProtocolOwner>(p => p.ProtocolModel.Id), Value = id },
            new TermsQuery { Field = Infer.Field<ProtocolOwner>(p => p.groupID), Terms = groupFilter },
            new BoolQuery
            {
                Should = new List<QueryContainer>
                {
                    new BoolQuery { MustNot = new List<QueryContainer> { new ExistsQuery { Field = Infer.Field<ProtocolOwner>(p => p.ProtocolModel.markAsDraft) } } },
                    new TermQuery { Field = Infer.Field<ProtocolOwner>(p => p.ProtocolModel.markAsDraft), Value = false }
                }
            }
        };

        if (startDate.HasValue || endDate.HasValue)
        {
            var dateRangeQuery = new DateRangeQuery
            {
                Field = Infer.Field<ProtocolOwner>(p => p.ProtocolModel.date)
            };

            if (startDate.HasValue)
                dateRangeQuery.GreaterThanOrEqualTo = startDate.Value;

            // With an end, the whole day counts. Without an end there is no upper limit.
            if (!string.IsNullOrEmpty(endTime) && endDate.HasValue)
            {
                dateRangeQuery.LessThan = endDate.Value.Date.AddDays(1);
            }

            filterQueries.Add(dateRangeQuery);
        }


        var decoded = Uri.UnescapeDataString(fieldValue).Trim();

        var isEmptySearch = decoded.Equals("__EMPTY__", StringComparison.OrdinalIgnoreCase);

        QueryContainer nestedFilter;
        if (isEmptySearch)
        {
            // Protocols without the field
            var hasField = new QueryContainerDescriptor<ProtocolOwner>()
            .Nested(nq => nq
                .Path(p => p.ProtocolModel.Schema.SelectMany(s => s.Elements))
                .Query(q => q.Term(t => t
                    .Field(f => f.ProtocolModel.Schema.SelectMany(s => s.Elements).SelectMany(e => e.ID))
                    .Value(fieldId)
                ))
            );

            // Protocols with the field but without a value
            var hasFieldButNoValue = new QueryContainerDescriptor<ProtocolOwner>()
            .Nested(nq => nq
                .Path(p => p.ProtocolModel.Schema.SelectMany(s => s.Elements))
                .Query(q => q.Bool(b => b
                    .Must(m => m.Term(t => t
                        .Field(f => f.ProtocolModel.Schema.SelectMany(s => s.Elements).SelectMany(e => e.ID))
                        .Value(fieldId)
                    ))
                    .MustNot(mn => mn.Exists(e => e
                        .Field(f => f.ProtocolModel.Schema.SelectMany(s => s.Elements).SelectMany(e => e.Value))
                    ))
                    .MustNot(mn => mn.Regexp(r => r
                        .Field(f => f.ProtocolModel.Schema.SelectMany(s => s.Elements).SelectMany(e => e.Value))
                        .Value(".*\\S.*")
                    ))
                ))
            );

            nestedFilter = new BoolQuery
            {
                Should = new List<QueryContainer>
                {
                    new BoolQuery { MustNot = new List<QueryContainer> { hasField } },
                    hasFieldButNoValue
                },
                MinimumShouldMatch = 1
            };
        }
        else
        {
            nestedFilter = new QueryContainerDescriptor<ProtocolOwner>()
            .Nested(nq => nq
                .Path(p => p.ProtocolModel.Schema.SelectMany(s => s.Elements))
                .Query(nq2 => nq2.Bool(b2 => b2.Must(
                    m1 => m1.Term(t => t.Field(f => f.ProtocolModel.Schema.SelectMany(s => s.Elements).SelectMany(e => e.ID)).Value(fieldId)),
                    // Finds the value in the same way as the search.
                    m2 => m2.Bool(bb => bb.Should(
                        bs => bs.Wildcard(w => w
                            .Field(p => p.ProtocolModel.Schema.SelectMany(s => s.Elements).SelectMany(e => e.Value))
                            .Value($"*{decoded}*")
                        ),
                        bs => bs.Fuzzy(fz => fz
                            .Field(p => p.ProtocolModel.Schema.SelectMany(s => s.Elements).SelectMany(e => e.Value))
                            .Value(decoded)
                            .Fuzziness(Fuzziness.Auto)
                        )
                    ))
                ))));
        }

        var finalFilters = filterQueries.Concat(new QueryContainer[] { nestedFilter }).ToArray();

        var fetchSize = pageSize + 1; // One more, to see if there is a next page

        ISearchResponse<ProtocolOwner>? response = null;
        try
        {
            response = await _osClient.SearchAsync<ProtocolOwner>(s => s
                .Index("protocols")
                .From(page * pageSize)
                .Size(fetchSize)
                .TrackTotalHits(true)
                .Sort(ss => ss.Descending(f => f.ProtocolModel.date).Ascending(new Field("_id")))
                .Query(q => q.Bool(b => b.Filter(finalFilters)))
                .Source(src => src.Includes(i => i
                    .Field(f => f.Id)
                    .Field(f => f.ProtocolModel)
                    .Field(f => f.userID)
                    .Field(f => f.groupID)
                )), HttpContext.RequestAborted
            );
        }
        catch (OpenSearchClientException ex)
        {
            return Problem("Error while searching for protocols", statusCode: 500);
        }

        if (response == null || !response.IsValid)
        {
            _logger.LogError("OpenSearch request failed: {ErrorType}", response?.ServerError?.Error?.Type);
            return Problem("Error while searching for protocols", statusCode: 500);
        }

        var hasMore = response.Documents.Count > pageSize;

        var returnedDocs = response.Documents.Take(pageSize).ToList();

        var total = response.HitsMetadata?.Total?.Value ?? returnedDocs.Count;

        var matchingProtocols = new List<object>();
        foreach (var protocol in returnedDocs)
        {
            var fieldElement = protocol.ProtocolModel.Schema
                .SelectMany(schema => schema.Elements)
                .FirstOrDefault(element => string.Equals(element.ID, fieldId, StringComparison.OrdinalIgnoreCase));

            var allValues = fieldElement?.Value?
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v.Trim())
                .ToList() ?? new List<string>();

            List<string> matchingValues;

            if (isEmptySearch)
            {
                matchingValues = allValues.Any() ? new List<string>() : new List<string> { "__EMPTY__" };
            }
            else
            {
                matchingValues = allValues
                    .Where(v => string.Equals(v, decoded, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }
            matchingProtocols.Add(new
            {
                ProtocolId = protocol.ProtocolModel.Id,
                Date = protocol.ProtocolModel.date,
                State = protocol.ProtocolModel.State.ToString(),
                FieldId = fieldId,
                MatchingValues = matchingValues,
                AllFieldValues = fieldElement?.Value?.Where(v => !string.IsNullOrWhiteSpace(v)).Cast<string>().ToList() ?? new List<string>(),
                ProtocolName = string.Join("-", protocol.ProtocolModel.NameFieldOfProtocol ?? new List<string>()),
                UserID = protocol.userID,
                GroupIDs = protocol.groupID?.ToList() ?? new List<string>()
            });
        }

        var result = new
        {
            TemplateId = id,
            FieldId = fieldId,
            SearchValue = isEmptySearch ? "__EMPTY__" : decoded,
            StartDate = startDate,
            EndDate = endDate,
            Page = page,
            PageSize = pageSize,
            TotalMatchingProtocols = total,
            HasNextPage = hasMore,
            MatchingProtocols = matchingProtocols.OrderByDescending(p => ((dynamic)p).Date).ToList()
        };

        return Ok(result);
    }

    private (bool Success, IActionResult? ErrorResult, string[] GroupFilter) ComputeFinalGroupFilter(UserEntity foundUser, bool onlyOwnGroup)
    {
        var authorizedGroupIdsExpanded = GroupAccessHelper.GetStatisticGroupIds(
            foundUser, _dbContext, includeChildGroups: true);

        if (!authorizedGroupIdsExpanded.Any())
            return (false, Forbid(), Array.Empty<string>());

        HashSet<Guid> finalAuthorizedGroupIds = new HashSet<Guid>(authorizedGroupIdsExpanded);

        if (onlyOwnGroup)
        {
            finalAuthorizedGroupIds = new HashSet<Guid>(GroupAccessHelper.GetStatisticGroupIds(
                foundUser, _dbContext, includeChildGroups: false));

            if (!finalAuthorizedGroupIds.Any())
                return (false, Forbid(), Array.Empty<string>());
        }

        return (true, null, finalAuthorizedGroupIds.Select(g => g.ToString()).ToArray());
    }
}
