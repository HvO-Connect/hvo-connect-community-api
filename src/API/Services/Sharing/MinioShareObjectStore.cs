using Minio;
using Minio.DataModel.Args;

namespace API.Services.Sharing;

// Uses the bucket of the templates, because some storage providers only offer one bucket.
public sealed class MinioShareObjectStore : IShareObjectStore
{
    private readonly IMinioClient _minio;
    private readonly ILogger<MinioShareObjectStore> _logger;
    private readonly string _bucket;

    public MinioShareObjectStore(IMinioClient minio, IConfiguration configuration, ILogger<MinioShareObjectStore> logger)
    {
        _minio = minio;
        _logger = logger;
        _bucket = configuration["TemplatesBucketName"] ?? "templates";
    }

    public async Task PutAsync(string key, byte[] content, CancellationToken ct)
    {
        await using var stream = new MemoryStream(content);
        await _minio.PutObjectAsync(new PutObjectArgs()
            .WithBucket(_bucket)
            .WithObject(key)
            .WithStreamData(stream)
            .WithObjectSize(content.Length)
            .WithContentType("application/octet-stream"), ct).ConfigureAwait(false);
    }

    public async Task<byte[]?> GetAsync(string key, CancellationToken ct)
    {
        try
        {
            using var ms = new MemoryStream();
            await _minio.GetObjectAsync(new GetObjectArgs()
                .WithBucket(_bucket)
                .WithObject(key)
                .WithCallbackStream(s => s.CopyTo(ms)), ct).ConfigureAwait(false);
            return ms.Length == 0 ? null : ms.ToArray();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "share object {Key} could not be read", key);
            return null;
        }
    }

    // The bucket keeps old versions, so all of them must be deleted.
    public async Task<bool> DeleteAllVersionsAsync(string key)
    {
        try
        {
            var versionIds = new List<string?>();
            var listArgs = new ListObjectsArgs().WithBucket(_bucket).WithPrefix(key).WithVersions(true);
            await foreach (var item in _minio.ListObjectsEnumAsync(listArgs).ConfigureAwait(false))
            {
                if (string.Equals(item.Key, key, StringComparison.Ordinal))
                    versionIds.Add(item.VersionId);
            }

            if (versionIds.Count == 0)
                versionIds.Add(null);

            foreach (var versionId in versionIds)
            {
                var args = new RemoveObjectArgs().WithBucket(_bucket).WithObject(key);
                if (!string.IsNullOrEmpty(versionId))
                    args = args.WithVersionId(versionId);
                await _minio.RemoveObjectAsync(args).ConfigureAwait(false);
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "share object {Key} could not be deleted; cleanup will retry", key);
            return false;
        }
    }
}
