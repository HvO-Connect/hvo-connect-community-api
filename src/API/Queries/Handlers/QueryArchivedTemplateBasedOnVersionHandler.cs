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
        // Every version has its own key.
        var versionedKey = $"{request.Id}/v{request.RequiredVersion}";
        try
        {
            var (versionedTemplate, _) = await _mediator.Send(
                new QueryArchivedTemplate(request.BucketName, versionedKey, null), cancellationToken);
            if (versionedTemplate is not null)
            {
                return versionedTemplate;
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "No object found at versioned key {Key}, falling back to legacy lookup via native bucket versioning", versionedKey);
        }

        // Older versions only exist as a version of the shared object.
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

        await foreach (var version in versions.WithCancellation(cancellationToken))
        {

            var (tempVersionedTemplate, objectStats) = await _mediator.Send(new QueryArchivedTemplate(request.BucketName, request.Id, version.VersionId), cancellationToken);
            if (tempVersionedTemplate == null || tempVersionedTemplate.version != request.RequiredVersion)
            {
                continue;
            }

            _logger.LogDebug("Found version {VersionId} for document {Id}", version.VersionId, request.Id);

            return tempVersionedTemplate;
        }

        return null;
    }
}
