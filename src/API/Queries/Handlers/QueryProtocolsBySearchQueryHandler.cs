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

        if (!readOwn.Any() && !readGroup.Any())
            return new List<ProtocolOwner>();

        var shouldClauses = new List<Func<QueryContainerDescriptor<ProtocolOwner>, QueryContainer>>();

        if (readOwn.Any())
        {
            shouldClauses.Add(s => s.Bool(b => b.Must(
                m => m.Term(t => t.Field(f => f.userID).Value(userIdStr)),
                m => m.Terms(t => t.Field(f => f.groupID).Terms(readOwn))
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

        var hasQuery = !string.IsNullOrWhiteSpace(request.SearchQuery);

        var response = await _osClient.SearchAsync<ProtocolOwner>(s => s
            .Index("protocols")
            .From(request.Page * 10)
            .Size(10)
            .Sort(ss => ss.Descending(f => f.ProtocolModel.date)
                          .Ascending(new Field("_id")))
            .Query(q => q.Bool(b => b
                .Should(shouldClauses.ToArray())
                .MinimumShouldMatch(1)
                .Must(m => hasQuery
                    ? m.Nested(n => n
                        .Path(p => p.ProtocolModel.Schema.SelectMany(s => s.Elements))
                        .Query(nq => nq.Bool(bq => bq.Should(
                            bs => bs.Wildcard(w => w
                                .Field(p => p.ProtocolModel.Schema.SelectMany(s => s.Elements).SelectMany(e => e.Value))
                                .Value($"*{request.SearchQuery}*")
                            ),
                            bs => bs.Fuzzy(fz => fz
                                .Field(p => p.ProtocolModel.Schema.SelectMany(s => s.Elements).SelectMany(e => e.Value))
                                .Value(request.SearchQuery)
                                .Fuzziness(Fuzziness.Auto)
                            )
                        )))
                    )
                    : m.MatchAll()
                )
            ))
        , cancellationToken);

        if (!response.IsValid)
        {
            _logger.LogError(response.ServerError.ToString());
            return null;
        }

        if (response.Documents.Count == 0)
        {
            return [];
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
