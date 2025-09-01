using HVO.Domain;

using MediatR;

namespace API.Queries;

public sealed record QueryProtocolsBySearchQuery(string SearchQuery,Guid QueryingUserId,HashSet<Guid> ReadOwnGroupIds,HashSet<Guid> ReadGroupProtocolsGroupIds,int Page = 0) : IRequest<List<ProtocolOwner>?>;
