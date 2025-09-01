using HVO.Domain;
using MediatR;
using Minio;
using Minio.DataModel;
using Minio.DataModel.Args;

namespace API.Queries.Handlers;

public class QueryArchivedTemplateBasedOnVersionHandler : IRequestHandler<QueryArchivedTemplateBasedOnVersion, TemplateOwner?>
{
    private readonly IMinioClient _minioClient;
    private readonly ILogger<QueryArchivedTemplateBasedOnVersionHandler> _logger;
    private readonly IMediator _mediator;

    public QueryArchivedTemplateBasedOnVersionHandler(IMediator mediator, IMinioClient minioClient, ILogger<QueryArchivedTemplateBasedOnVersionHandler> logger)
    {
        _mediator = mediator;
        _minioClient = minioClient;
        _logger = logger;
    }

    public async Task<TemplateOwner?> Handle(QueryArchivedTemplateBasedOnVersion request, CancellationToken cancellationToken)
    {
        // Get all versions from our template objects
        var listObjectsArgs = new ListObjectsArgs();

        listObjectsArgs.WithRecursive(true)
            ?
            .WithBucket(request.BucketName)
            ?
            .WithPrefix(request.Id)
            ?
            .WithVersions(true);

        IAsyncEnumerable<Item>? versions = _minioClient.ListObjectsEnumAsync(listObjectsArgs, cancellationToken);
        if (versions == null)
        {
            return null;
        }

        // iterate over all existing versions to find the correct one
        await foreach (var version in versions.WithCancellation(cancellationToken))
        {

            var (tempVersionedTemplate, objectStats) = await _mediator.Send(new QueryArchivedTemplate(request.BucketName, request.Id, version.VersionId), cancellationToken);
            if (tempVersionedTemplate == null || tempVersionedTemplate.version != request.RequiredVersion)
            {
                continue;
            }

            return tempVersionedTemplate;
        }

        return null;
    }
}
