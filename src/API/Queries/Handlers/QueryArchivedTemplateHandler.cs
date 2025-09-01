using System.Text;
using System.Text.Json;
using HVO.Domain;
using MediatR;
using Minio;
using Minio.DataModel;
using Minio.DataModel.Args;

namespace API.Queries.Handlers;

public class QueryArchivedTemplateHandler : IRequestHandler<QueryArchivedTemplate, Tuple<TemplateOwner?, ObjectStat>>
{
    private readonly IMinioClient _minioClient;
    private readonly ILogger<QueryArchivedTemplateHandler> _logger;

    public QueryArchivedTemplateHandler(IMinioClient minioClient, ILogger<QueryArchivedTemplateHandler> logger)
    {
        _minioClient = minioClient;
        _logger = logger;
    }

    public async Task<Tuple<TemplateOwner?, ObjectStat>> Handle(QueryArchivedTemplate request, CancellationToken cancellationToken)
    {
        if (_minioClient == null)
            return null;
        var tempTaskCompletionSource = new TaskCompletionSource<string>();
        var getObjectArgs = new GetObjectArgs();
        getObjectArgs
            .WithObject(request.Id)?
            .WithBucket(request.BucketName)?
            .WithCallbackStream(stream =>
            {
                using var reader = new StreamReader(stream, Encoding.UTF8);
                var content = reader.ReadToEnd();
                tempTaskCompletionSource.SetResult(content);
            });

        if (request.VersionId != null)
        {
            getObjectArgs.WithVersionId(request.VersionId);
        }

        // retrieve template based on versionId
        var objectStats = await _minioClient.GetObjectAsync(getObjectArgs, cancellationToken);

        // Deserialize Object data into proper data type
        var templateContent = await tempTaskCompletionSource.Task;
        try
        {
            var tempDoc = JsonDocument.Parse(templateContent);
        }
        catch (JsonException exception)
        {
            _logger.LogDebug("Document {RequestId} with version {RequestVersionId} from Minio is not valid JSON", request.Id, request.VersionId);
            _logger.LogError(exception.Message);
        }

        _logger.LogDebug("Serialization attempt: Document {RequestId} with version {RequestVersionId} from Minio", request.Id, request.VersionId);
        var tempVersionedTemplate = JsonSerializer.Deserialize<TemplateOwner>(templateContent);
        return new Tuple<TemplateOwner?, ObjectStat>(tempVersionedTemplate, objectStats);
    }
}
