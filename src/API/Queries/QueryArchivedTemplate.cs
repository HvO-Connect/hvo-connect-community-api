using HVO.Domain;
using MediatR;
using Minio.DataModel;

namespace API.Queries;

public sealed record QueryArchivedTemplate(string BucketName, string Id, string? VersionId): IRequest<Tuple<TemplateOwner?, ObjectStat>>;
