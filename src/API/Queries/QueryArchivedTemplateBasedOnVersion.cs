using HVO.Domain;
using MediatR;

namespace API.Queries;

public sealed record QueryArchivedTemplateBasedOnVersion(string BucketName, string Id, int RequiredVersion)
    : IRequest<TemplateOwner?>;
