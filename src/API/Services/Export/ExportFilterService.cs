using API.Data;
using HVO.Domain;
using HVO.Domain.Data;
using Microsoft.EntityFrameworkCore;
using OpenSearch.Client;

namespace API.Services.Export;

public sealed class ExportFilterService : IExportFilterService
{
    private readonly ApplicationDbContext _dbContext;
    private readonly IOpenSearchClient _osClient;
    private readonly ILogger<ExportFilterService> _logger;

    public ExportFilterService(
        ApplicationDbContext dbContext,
        IOpenSearchClient osClient,
        ILogger<ExportFilterService> logger)
    {
        _dbContext = dbContext;
        _osClient = osClient;
        _logger = logger;
    }

    public async Task<ExportFilterResult> GetFilteredDataAsync(
        UserEntity requestingUser,
        string scope,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
        bool includeProtocols,
        bool includeTemplates,
        CancellationToken ct = default)
    {
        var isGlobal = string.Equals(scope, "all", StringComparison.OrdinalIgnoreCase);

        List<Guid> groupIds;
        if (isGlobal)
        {
            groupIds = await _dbContext.Groups
                .AsNoTracking()
                .Select(g => g.Id)
                .ToListAsync(ct)
                .ConfigureAwait(false);
        }
        else
        {
            // Groups of the user
            groupIds = GroupAccessHelper.GetAuthorizedGroupIds(
                requestingUser,
                _dbContext,
                includeSelfMembership: true);
        }

        var groupIdStrings = groupIds.Select(id => id.ToString()).ToList();

        var hiorgGroupNames = isGlobal
            ? (IReadOnlyList<string>)[]
            : requestingUser.HiorgGroupNames;

        var protocolIds = new List<string>();
        if (includeProtocols)
        {
            // The field is already a keyword, so it has no ".keyword".
            protocolIds = await QueryOpenSearchIdsAsync<ProtocolOwner>(
                "protocols",
                groupIdField: "groupID",
                groupIdStrings,
                isGlobal,
                dateFrom,
                dateTo,
                ct).ConfigureAwait(false);
        }

        var templateIds = new List<string>();
        if (includeTemplates)
        {
            // The date range only applies to protocols. Templates have no date and would all be missing.
            templateIds = await QueryOpenSearchIdsAsync<TemplateOwner>(
                "templates",
                groupIdField: "groupID.keyword",
                groupIdStrings,
                isGlobal,
                dateFrom: null,
                dateTo: null,
                ct).ConfigureAwait(false);
        }

        return new ExportFilterResult(
            GroupIds: groupIds,
            HiorgGroupNames: hiorgGroupNames,
            ProtocolIds: protocolIds,
            TemplateIds: templateIds
        );
    }

    private async Task<List<string>> QueryOpenSearchIdsAsync<T>(
        string index,
        string groupIdField,
        List<string> groupIdStrings,
        bool isGlobal,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
        CancellationToken ct) where T : class
    {
        const int PageSize = 1000;
        var allIds = new List<string>();
        var from = 0;

        while (true)
        {
            var response = await _osClient.SearchAsync<T>(s =>
            {
                s = s.Index(index).From(from).Size(PageSize).Source(sf => sf.Includes(i => i.Field("_id")));

                s = s.Query(q =>
                {
                    if (isGlobal && dateFrom == null && dateTo == null)
                        return q.MatchAll();

                    return q.Bool(b =>
                    {
                        var mustClauses = new List<Func<QueryContainerDescriptor<T>, QueryContainer>>();

                        if (!isGlobal && groupIdStrings.Count > 0)
                        {
                            mustClauses.Add(m => m.Terms(t => t.Field(groupIdField).Terms(groupIdStrings)));
                        }

                        // The dates of the protocols are local time without a time zone, so nothing is converted to
                        // UTC.
                        var (fromDay, toDayExclusive) = LocalDateTimeParser.ToDayRange(dateFrom?.DateTime, dateTo?.DateTime);
                        if (fromDay.HasValue)
                        {
                            var fromValue = fromDay.Value;
                            mustClauses.Add(m => m.DateRange(r => r
                                .Field("ProtocolModel.date")
                                .GreaterThanOrEquals(DateMath.FromString(fromValue.ToString("o", System.Globalization.CultureInfo.InvariantCulture)))));
                        }

                        if (toDayExclusive.HasValue)
                        {
                            var toValue = toDayExclusive.Value;
                            mustClauses.Add(m => m.DateRange(r => r
                                .Field("ProtocolModel.date")
                                .LessThan(DateMath.FromString(toValue.ToString("o", System.Globalization.CultureInfo.InvariantCulture)))));
                        }

                        if (mustClauses.Count == 0)
                            b = b.Must(m => m.MatchAll());
                        else
                            b = b.Must(mustClauses.ToArray());

                        return b;
                    });
                });

                return s;
            }, ct).ConfigureAwait(false);

            if (!response.IsValid)
            {
                _logger.LogWarning("OpenSearch query on index '{Index}' returned invalid response: {Error}",
                    index, response.ServerError?.Error?.Type ?? "unknown");
                break;
            }

            var hits = response.Hits.ToList();
            foreach (var hit in hits)
            {
                if (hit.Id is not null) allIds.Add(hit.Id);
            }

            if (hits.Count < PageSize)
                break;

            from += PageSize;
        }

        _logger.LogDebug("OpenSearch index '{Index}' returned {Count} IDs for export", index, allIds.Count);
        return allIds;
    }
}
