using System.Globalization;
using API.Controllers.CsvExport.Models.Internal;
using API.Data;
using HVO.Domain;
using HVO.Domain.Data;
using Microsoft.EntityFrameworkCore;
using OpenSearch.Client;

namespace API.Controllers.CsvExport.Resolver;

public sealed class ProtocolResolver
{
    private static readonly StringComparer GroupNameComparer =
        StringComparer.Create(CultureInfo.GetCultureInfo("de-DE"), ignoreCase: true);

    private readonly IOpenSearchClient _osClient;
    private readonly ApplicationDbContext _dbContext;

    public ProtocolResolver(
        IOpenSearchClient osClient,
        ApplicationDbContext dbContext)
    {
        _osClient = osClient;
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<ProtocolGroupBucket>> ResolveAsync(
        UserEntity user,
        string templateId,
        DateTimeOffset startTime,
        DateTimeOffset endTime,
        bool onlyOwnGroup,
        CancellationToken cancellationToken)
    {
        ValidateRequest(templateId,startTime,endTime);

        var (normalizedStart, normalizedEnd) =
            NormalizeToFullDays(startTime, endTime);

        var templateName = await ResolveTemplateNameAsync(
            templateId,
            cancellationToken).ConfigureAwait(false);

        var authorizedGroupIds = ResolveAuthorizedGroupIds(
            user,
            onlyOwnGroup);

        if (authorizedGroupIds.Count == 0)
        {
            throw new UnauthorizedAccessException(
                "User has no permission to read statistics.");
        }

        var authorizedGroupIdStrings = authorizedGroupIds
            .Select(id => id.ToString())
            .ToArray();

        var startDate = normalizedStart.DateTime;
        var endDate = normalizedEnd.DateTime;

        var searchResponse = await _osClient.SearchAsync<ProtocolOwner>(
            descriptor => descriptor
                .Index("protocols")
                .Size(10000)
                .Query(query => query
                    .Bool(boolean => boolean
                        .Filter(
                            filter => filter.Term(term => term
                                .Field(protocol => protocol.ProtocolModel.Id)
                                .Value(templateId)),

                            filter => filter.DateRange(range => range
                                .Field(protocol => protocol.ProtocolModel.date)
                                .GreaterThanOrEquals(startDate)
                                .LessThanOrEquals(endDate)),

                            filter => filter.Terms(terms => terms
                                .Field(protocol => protocol.groupID)
                                .Terms(authorizedGroupIdStrings)),

                            filter => filter.Bool(draftFilter => draftFilter
                                .Should(
                                    should => should.Bool(missingDraft =>
                                        missingDraft.MustNot(mustNot =>
                                            mustNot.Exists(exists => exists
                                                .Field(protocol =>
                                                    protocol.ProtocolModel.markAsDraft)))),

                                    should => should.Term(term => term
                                        .Field(protocol =>
                                            protocol.ProtocolModel.markAsDraft)
                                        .Value(false)))
                                .MinimumShouldMatch(1)
                            )
                        )
                    )
                ),
            cancellationToken).ConfigureAwait(false);

        if (!searchResponse.IsValid)
        {
            throw new InvalidOperationException(
                "Protocols could not be loaded from OpenSearch.");
        }

        var protocols = searchResponse.Hits
            .Select(hit =>
            {
                var protocol = hit.Source;
                protocol.Id = hit.Id;
                return protocol;
            })
            .ToList();

        if (protocols.Count == 0)
        {
            return Array.Empty<ProtocolGroupBucket>();
        }

        var resolvedProtocols = protocols
            .Select(protocol =>
            {
                var groupId = ResolveFillingGroupId(protocol);

                return new ResolvedProtocol
                {
                    ProtocolId = protocol.Id,
                    TemplateId = protocol.ProtocolModel.Id,
                    TemplateVersion = protocol.ProtocolModel.version,
                    Date = protocol.ProtocolModel.date,
                    UserId = protocol.userID,
                    GroupId = groupId,
                    Protocol = protocol
                };
            })
            .ToList();

        var parsedGroupIds = resolvedProtocols
            .Select(protocol => protocol.GroupId)
            .Distinct(StringComparer.Ordinal)
            .Select(groupId =>
            {
                if (!Guid.TryParse(groupId, out var parsed))
                {
                    throw new InvalidOperationException(
                        $"Invalid group ID '{groupId}' in protocol data.");
                }

                return parsed;
            })
            .ToList();

        var groupNames = await GroupDisplayNames.DisambiguateAsync(
            _dbContext,
            await _dbContext.Groups
                .AsNoTracking()
                .Where(group => parsedGroupIds.Contains(group.Id))
                .ToDictionaryAsync(
                    group => group.Id,
                    group => group.Name,
                cancellationToken).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);

        var result = resolvedProtocols
            .GroupBy(
                protocol => protocol.GroupId,
                StringComparer.Ordinal)
            .Select(group =>
            {
                var groupId = Guid.Parse(group.Key);

                return new ProtocolGroupBucket
                {
                    TemplateId = templateId,
                    TemplateName = templateName,
                    GroupId = groupId,
                    GroupName = groupNames.TryGetValue(
                        groupId,
                        out var groupName)
                            ? groupName
                            : groupId.ToString(),

                    Protocols = group
                        .OrderBy(protocol => protocol.Date)
                        .ToList()
                };
            })
            .OrderBy(group => group.GroupName, GroupNameComparer)
            .ToList();

        return result;
    }

    private async Task<string> ResolveTemplateNameAsync(
        string templateId,
        CancellationToken cancellationToken)
    {
        var response = await _osClient.SearchAsync<TemplateOwner>(descriptor => descriptor
            .Index("templates")
            .Size(1)
            .Query(query => query.Ids(ids => ids.Values(templateId))), cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsValid || response.Hits.Count == 0)
        {
            throw new ArgumentException(
                $"Die Protokollvorlage '{templateId}' wurde nicht gefunden.",
                nameof(templateId));
        }

        var templateName = response.Hits.First().Source?.templateModel?.Name;

        if (string.IsNullOrWhiteSpace(templateName))
        {
            throw new InvalidOperationException(
                $"Die Protokollvorlage '{templateId}' hat keinen Namen.");
        }

        return templateName;
    }

    private HashSet<Guid> ResolveAuthorizedGroupIds(
        UserEntity user,
        bool onlyOwnGroup)
    {
        var groupIds = GroupAccessHelper.GetStatisticGroupIds(
            user,
            _dbContext,
            includeChildGroups: !onlyOwnGroup);

        return groupIds.ToHashSet();
    }

    private static string ResolveFillingGroupId(
        ProtocolOwner protocol)
    {
        var groupIds = protocol.groupID?
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToList()
            ?? new List<string>();

        return groupIds.Count switch
        {
            0 => throw new InvalidOperationException(
                $"Protocol '{protocol.Id}' has no filling group."),

            1 => groupIds[0],

            _ => throw new InvalidOperationException(
                $"Protocol '{protocol.Id}' has multiple filling groups. " +
                "CSV export currently supports exactly one filling group per protocol.")
        };
    }

    private static void ValidateRequest(
        string templateId,
        DateTimeOffset startTime,
        DateTimeOffset endTime)
    {
        if (string.IsNullOrWhiteSpace(templateId))
        {
            throw new ArgumentException(
                "TemplateId is required.",
                nameof(templateId));
        }

        // Only the days are compared, because the times are set to full days anyway.
        if (startTime.Date > endTime.Date)
        {
            throw new ArgumentException(
                "Start time cannot be after end time.",
                nameof(startTime));
        }
    }

    // Sets the start to the beginning and the end to the last moment of its day. Uses the offset of each value, so
    // that the day does not change.
    internal static (DateTimeOffset Start, DateTimeOffset End) NormalizeToFullDays(
        DateTimeOffset startTime,
        DateTimeOffset endTime)
    {
        var normalizedStart = new DateTimeOffset(startTime.Date, startTime.Offset);
        var normalizedEnd = new DateTimeOffset(endTime.Date, endTime.Offset)
            .AddDays(1)
            .AddTicks(-1);

        return (normalizedStart, normalizedEnd);
    }
}
