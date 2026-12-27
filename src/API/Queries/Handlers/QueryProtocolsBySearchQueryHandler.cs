using HVO.Domain;
using MediatR;
using OpenSearch.Client;

namespace API.Queries;

public class
    QueryProtocolsBySearchQueryHandler : IRequestHandler<QueryProtocolsBySearchQuery, List<ProtocolOwner>?>
{
    private readonly IOpenSearchClient _osClient;
    private readonly ILogger<QueryProtocolsBySearchQueryHandler> _logger;

    public QueryProtocolsBySearchQueryHandler(IOpenSearchClient osClient, ILogger<QueryProtocolsBySearchQueryHandler> logger)
    {
        _osClient = osClient;
        _logger = logger;
    }

    public async Task<List<ProtocolOwner>?> Handle(QueryProtocolsBySearchQuery request, CancellationToken cancellationToken)
    {
        var userIdStr = request.QueryingUserId.ToString();

        var readOwn = (request.ReadOwnGroupIds ?? Enumerable.Empty<Guid>())
            .Select(g => g.ToString())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToHashSet(StringComparer.Ordinal);

        var readGroup = (request.ReadGroupProtocolsGroupIds ?? Enumerable.Empty<Guid>())
            .Select(g => g.ToString())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToHashSet(StringComparer.Ordinal);

        var readChild = (request.ReadChildGroupProtocolsGroupIds ?? Enumerable.Empty<Guid>())
            .Select(g => g.ToString())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToHashSet(StringComparer.Ordinal);

        var memberGroups = (request.MemberGroupIds ?? Enumerable.Empty<Guid>())
            .Select(g => g.ToString())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToHashSet(StringComparer.Ordinal);

        if (!readOwn.Any() && !readGroup.Any() && !readChild.Any() && !memberGroups.Any())
            return new List<ProtocolOwner>();

        var shouldClauses = new List<Func<QueryContainerDescriptor<ProtocolOwner>, QueryContainer>>();

        if (readOwn.Any())
        {
            shouldClauses.Add(s => s.Bool(b => b.Must(
                m => m.Term(t => t.Field(f => f.userID).Value(userIdStr)),
                m => m.Terms(t => t.Field(f => f.groupID).Terms(readOwn))
            )));
        }

        // Own protocols, only drafts and rejected ones
        if (memberGroups.Any())
        {
            shouldClauses.Add(s => s.Bool(b => b.Must(
                m => m.Term(t => t.Field(f => f.userID).Value(userIdStr)),
                m => m.Terms(t => t.Field(f => f.groupID).Terms(memberGroups)),
                m => m.Bool(bb => bb
                    .Should(
                        sh => sh.Term(t => t.Field(f => f.ProtocolModel.markAsDraft).Value(true)),
                        sh => sh.Term(t => t.Field(f => f.ProtocolModel.State).Value(ProtocolState.NotApproved))
                    )
                    .MinimumShouldMatch(1)
                )
            )));
        }

        if (readGroup.Any())
        {
            shouldClauses.Add(s => s.Bool(b => b
                .Must(m => m.Terms(t => t.Field(f => f.groupID).Terms(readGroup)))
                .MustNot(
                    mn => mn.Term(t => t.Field(f => f.userID).Value(userIdStr)),
                    mn => mn.Term(t => t.Field(f => f.ProtocolModel.markAsDraft).Value(true))
                )
            ));
        }

        if (readChild.Any())
        {
            // Protocols of others in subgroups, no drafts
            shouldClauses.Add(s => s.Bool(b => b
                .Must(m => m.Terms(t => t.Field(f => f.groupID).Terms(readChild)))
                .MustNot(
                    mn => mn.Term(t => t.Field(f => f.userID).Value(userIdStr)),
                    mn => mn.Term(t => t.Field(f => f.ProtocolModel.markAsDraft).Value(true))
                )
            ));
        }

        var searchQuery = request.SearchQuery?.Trim() ?? string.Empty;
        var hasQuery = searchQuery.Length > 0;

        // Wildcard and fuzzy queries don't change the search text, but the index only has single words in lower case.
        // So the text is split and changed to lower case here.
        var searchWords = searchQuery
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.ToLowerInvariant())
            .ToArray();

        var filterClauses = new List<Func<QueryContainerDescriptor<ProtocolOwner>, QueryContainer>>();
        if (request.State.HasValue)
        {
            var st = request.State.Value;
            filterClauses.Add(f => f.Term(t => t.Field(p => p.ProtocolModel.State).Value(st)));
        }

        if (request.DateFrom.HasValue || request.DateTo.HasValue)
        {
            var (from, toExclusive) = LocalDateTimeParser.ToDayRange(request.DateFrom, request.DateTo);
            filterClauses.Add(f => f.DateRange(r =>
            {
                r.Field(p => p.ProtocolModel.date);
                if (from.HasValue) r.GreaterThanOrEquals(from.Value);
                if (toExclusive.HasValue) r.LessThan(toExclusive.Value);
                return r;
            }));
        }

        // Group and template only narrow the allowed protocols, so a group without access returns nothing.
        if (request.GroupId.HasValue)
        {
            var gid = request.GroupId.Value.ToString();
            filterClauses.Add(f => f.Term(t => t.Field(p => p.groupID).Value(gid)));
        }

        if (!string.IsNullOrWhiteSpace(request.TemplateId))
        {
            var tid = request.TemplateId;
            filterClauses.Add(f => f.Term(t => t.Field(p => p.ProtocolModel.Id).Value(tid)));
        }

        var response = await _osClient.SearchAsync<ProtocolOwner>(s => s
            .Index("protocols")
            .From(request.Page * 10)
            .Size(10)
            .Sort(ss => ss.Descending(f => f.ProtocolModel.date)
                          .Ascending(new Field("_id")))
            .Query(q => q.Bool(b => b
                .Filter(filterClauses.ToArray())
                .Should(shouldClauses.ToArray())
                .MinimumShouldMatch(1)
                .Must(m => hasQuery
                    ? m.Bool(mb => mb
                        .Should(
                            // Finds whole words in all fields, also with typos.
                            s1 => s1.Nested(n => n
                                .Path(p => p.ProtocolModel.Schema.SelectMany(s => s.Elements))
                                .Query(nq => nq.Match(mm => mm
                                    .Field(p => p.ProtocolModel.Schema.SelectMany(s => s.Elements).SelectMany(e => e.Value))
                                    .Query(searchQuery)
                                    .Fuzziness(Fuzziness.Auto)
                                    .Operator(Operator.Or)
                                ))
                            ),
                            // Also finds parts of a word, for example "roto" in "Protokoll".
                            s2 => s2.Nested(n => n
                                .Path(p => p.ProtocolModel.Schema.SelectMany(s => s.Elements))
                                .Query(nq => nq.Bool(bq => bq
                                    .Should(searchWords
                                        .Select(word => (Func<QueryContainerDescriptor<ProtocolOwner>, QueryContainer>)(
                                            w => w.Wildcard(wc => wc
                                                .Field(p => p.ProtocolModel.Schema.SelectMany(s => s.Elements).SelectMany(e => e.Value))
                                                .Value($"*{word}*")
                                            )
                                        ))
                                        .ToArray())
                                    .MinimumShouldMatch(1)
                                ))
                            ),
                            // The name of the template is not part of the fields.
                            s3 => s3.Match(mm => mm
                                .Field(p => p.ProtocolModel.templateName)
                                .Query(searchQuery)
                                .Fuzziness(Fuzziness.Auto)
                                .Operator(Operator.Or)
                            ),
                            s4 => s4.Match(mm => mm
                                .Field(p => p.ProtocolModel.NameFieldOfProtocol)
                                .Query(searchQuery)
                                .Fuzziness(Fuzziness.Auto)
                                .Operator(Operator.Or)
                            )
                        )
                        .MinimumShouldMatch(1)
                    )
                    : m.MatchAll()
                )
            ))
        , cancellationToken);

        if (!response.IsValid)
        {
            _logger.LogError("Protocol search failed: {Error}", response.ServerError.Error?.Type);
            return null;
        }

        if (response.Documents.Count == 0)
        {
            return new List<ProtocolOwner>();
        }

        var protocolOwners = response.Hits.Select(x =>
        {
            var to = x.Source;
            to.Id = x.Id;
            return to;
        });
        return protocolOwners.ToList();
    }
}
