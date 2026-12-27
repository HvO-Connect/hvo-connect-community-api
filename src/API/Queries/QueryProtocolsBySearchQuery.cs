using System;
using HVO.Domain;

using MediatR;

namespace API.Queries;

public sealed record QueryProtocolsBySearchQuery(
	string SearchQuery,
	Guid QueryingUserId,
	HashSet<Guid> ReadOwnGroupIds,
	HashSet<Guid> ReadGroupProtocolsGroupIds,
	HashSet<Guid> ReadChildGroupProtocolsGroupIds,
	HashSet<Guid> MemberGroupIds,
	DateTime? DateFrom = null,
	DateTime? DateTo = null,
	ProtocolState? State = null,
	Guid? GroupId = null,
	string? TemplateId = null,
	int Page = 0
) : IRequest<List<ProtocolOwner>?>;
