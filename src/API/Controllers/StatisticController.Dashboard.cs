using API.Controllers.CsvExport.Resolver;
using API.Controllers.ResponseTypes;
using API.Data;
using HVO.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OpenSearch.Client;

namespace API.Controllers;

public partial class StatisticController
{
    private const int DashboardTopCount = 5;

    internal enum DashboardRange
    {
        Today,
        Week,
        Month
    }

    // Time ranges in local time. The end is not included.
    internal readonly record struct DashboardPeriods(DateTime From, DateTime To, DateTime PreviousFrom, DateTime PreviousTo);

    // GET v1/statistic/dashboard?range=today|week|month
    // Overview of all groups whose statistics the user may read.
    [HttpGet, Route("dashboard"), Authorize, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetDashboard([FromQuery] string range = "week")
    {
        if (!TryParseDashboardRange(range, out var dashboardRange))
            return BadRequest("Invalid range. Use today, week or month.");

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

        var user = getLoggedInUserResult.Value;
        var ct = HttpContext.RequestAborted;

        var groupIds = GroupAccessHelper.GetStatisticGroupIds(user, _dbContext, includeChildGroups: true)
            .Select(g => g.ToString())
            .ToArray();
        if (groupIds.Length == 0)
            return Forbid();

        var periods = ComputeDashboardPeriods(LocalDateTimeParser.LocalNow(), dashboardRange);

        var searchResponse = await _osClient.SearchAsync<ProtocolOwner>(s => s
            .Index("protocols")
            .Size(0)
            .TrackTotalHits()
            .Query(q => DashboardProtocolQuery(q, groupIds, periods.From, periods.To))
            .Aggregations(a => a
                .Terms("groups", t => t.Field(p => p.groupID).Size(groupIds.Length))
                .Terms("templates", t => t.Field(p => p.ProtocolModel.Id).Size(10000))), ct);

        var previousResponse = await _osClient.CountAsync<ProtocolOwner>(c => c
            .Index("protocols")
            .Query(q => DashboardProtocolQuery(q, groupIds, periods.PreviousFrom, periods.PreviousTo)), ct);

        if (!searchResponse.IsValid || !previousResponse.IsValid)
            return Problem("Error while searching for protocols", statusCode: 500);

        var groupBuckets = ToCounts(searchResponse.Aggregations.Terms("groups"));
        var templateBuckets = ToCounts(searchResponse.Aggregations.Terms("templates"));

        var groupNames = await ResolveDashboardGroupNamesAsync(groupBuckets.Keys, ct);
        var templateNames = await ResolveDashboardTemplateNamesAsync(templateBuckets.Keys, ct);

        var (topGroups, moreGroups, moreGroupProtocols) = TopEntries(groupBuckets, groupNames);
        var (topTemplates, moreTemplates, moreTemplateProtocols) = TopEntries(templateBuckets, templateNames);

        return Ok(new StatisticDashboardResponse(
            Range: dashboardRange.ToString().ToLowerInvariant(),
            From: DateOnly.FromDateTime(periods.From),
            To: DateOnly.FromDateTime(periods.To.AddDays(-1)),
            ProtocolCount: searchResponse.Total,
            PreviousProtocolCount: previousResponse.Count,
            OpenApprovals: await CountOpenApprovalsAsync(user, ct),
            TopGroups: topGroups,
            MoreGroupCount: moreGroups,
            MoreGroupProtocolCount: moreGroupProtocols,
            TopTemplates: topTemplates,
            MoreTemplateCount: moreTemplates,
            MoreTemplateProtocolCount: moreTemplateProtocols));
    }

    internal static bool TryParseDashboardRange(string? value, out DashboardRange range)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "today":
                range = DashboardRange.Today;
                return true;
            case "week":
                range = DashboardRange.Week;
                return true;
            case "month":
                range = DashboardRange.Month;
                return true;
            default:
                range = default;
                return false;
        }
    }

    // Returns the range up to and including today, and a range of the same length right before.
    // "Today" is compared with yesterday until the same time, otherwise every morning would look like a decrease.
    internal static DashboardPeriods ComputeDashboardPeriods(DateTime now, DashboardRange range)
    {
        var today = now.Date;
        var to = today.AddDays(1);

        return range switch
        {
            DashboardRange.Today => new DashboardPeriods(today, to, today.AddDays(-1), now.AddDays(-1)),
            DashboardRange.Week => new DashboardPeriods(today.AddDays(-6), to, today.AddDays(-13), today.AddDays(-6)),
            _ => MonthPeriods(today, to),
        };

        static DashboardPeriods MonthPeriods(DateTime today, DateTime to)
        {
            var from = today.AddMonths(-1).AddDays(1);
            return new DashboardPeriods(from, to, from.AddMonths(-1), from);
        }
    }

    // Protocols of the allowed groups in the range, no drafts.
    private static QueryContainer DashboardProtocolQuery(
        QueryContainerDescriptor<ProtocolOwner> q, string[] groupIds, DateTime from, DateTime to)
    {
        return q.Bool(b => b.Filter(
            f => f.Terms(t => t.Field(p => p.groupID).Terms(groupIds)),
            f => f.DateRange(dr => dr
                .Field(p => p.ProtocolModel.date)
                .GreaterThanOrEquals(from)
                .LessThan(to)),
            f => f.Bool(d => d
                .Should(
                    s => s.Bool(bb => bb.MustNot(mn => mn.Exists(e => e.Field(p => p.ProtocolModel.markAsDraft)))),
                    s => s.Term(t => t.Field(p => p.ProtocolModel.markAsDraft).Value(false)))
                .MinimumShouldMatch(1))));
    }

    // Same protocols as in "Protokolle bewerten", independent of the range.
    private async Task<long?> CountOpenApprovalsAsync(UserEntity user, CancellationToken ct)
    {
        var evalAuth = await new EvaluationAuthorizationService(_dbContext).BuildForUserAsync(user);
        if (!evalAuth.DirectManageGroups.Any() && !evalAuth.ParentsWithChildAccess.Any())
            return null;

        var shouldClauses = await EvaluationProtocolQuery.BuildShouldClausesAsync(_osClient, _dbContext, evalAuth, ct);
        if (shouldClauses.Count == 0)
            return 0;

        var response = await _osClient.CountAsync<ProtocolOwner>(c => c
            .Index("protocols")
            .Query(q => q.Bool(b => b
                .Filter(
                    f => f.Term(t => t.Field(p => p.ProtocolModel.State).Value(ProtocolState.InApproval)),
                    f => f.Term(t => t.Field(p => p.ProtocolModel.markAsDraft).Value(false)))
                .Should(shouldClauses.ToArray())
                .MinimumShouldMatch(1))), ct);

        return response.IsValid ? response.Count : 0;
    }

    private static Dictionary<string, long> ToCounts(TermsAggregate<string>? aggregate)
    {
        return (aggregate?.Buckets ?? Enumerable.Empty<KeyedBucket<string>>())
            .Where(b => (b.DocCount ?? 0) > 0)
            .ToDictionary(b => b.Key, b => b.DocCount ?? 0, StringComparer.Ordinal);
    }

    internal static (List<StatisticDashboardEntry> Top, int MoreCount, long MoreProtocolCount) TopEntries(
        IReadOnlyDictionary<string, long> counts, IReadOnlyDictionary<string, string> names)
    {
        var ordered = counts
            .Select(entry => new StatisticDashboardEntry(
                entry.Key,
                names.TryGetValue(entry.Key, out var name) ? name : entry.Key,
                entry.Value))
            .OrderByDescending(entry => entry.Count)
            .ThenBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var rest = ordered.Skip(DashboardTopCount).ToList();
        return (ordered.Take(DashboardTopCount).ToList(), rest.Count, rest.Sum(entry => entry.Count));
    }

    private async Task<Dictionary<string, string>> ResolveDashboardGroupNamesAsync(IEnumerable<string> groupIds, CancellationToken ct)
    {
        var ids = groupIds.Select(id => Guid.TryParse(id, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
        if (ids.Count == 0)
            return new Dictionary<string, string>(StringComparer.Ordinal);

        var names = await _dbContext.Groups
            .AsNoTracking()
            .Where(g => ids.Contains(g.Id))
            .ToDictionaryAsync(g => g.Id, g => g.Name, ct);

        var displayNames = await GroupDisplayNames.DisambiguateAsync(_dbContext, names, ct);
        return displayNames.ToDictionary(entry => entry.Key.ToString(), entry => entry.Value, StringComparer.Ordinal);
    }

    private async Task<Dictionary<string, string>> ResolveDashboardTemplateNamesAsync(IEnumerable<string> templateIds, CancellationToken ct)
    {
        var ids = templateIds.ToList();
        if (ids.Count == 0)
            return new Dictionary<string, string>(StringComparer.Ordinal);

        var response = await _osClient.SearchAsync<TemplateOwner>(s => s
            .Index("templates")
            .Size(ids.Count)
            .Query(q => q.Ids(i => i.Values(ids))), ct);

        if (!response.IsValid)
            return new Dictionary<string, string>(StringComparer.Ordinal);

        return response.Hits
            .Where(hit => !string.IsNullOrWhiteSpace(hit.Source?.templateModel?.Name))
            .ToDictionary(hit => hit.Id, hit => hit.Source!.templateModel!.Name, StringComparer.Ordinal);
    }
}
