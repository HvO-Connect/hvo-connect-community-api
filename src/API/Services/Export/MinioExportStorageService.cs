using System.Text.RegularExpressions;
using API.Models;
using Microsoft.Extensions.Configuration;
using Minio;
using Minio.DataModel.Args;
using Minio.DataModel.Tags;
using Minio.Exceptions;

namespace API.Services.Export;

public sealed class MinioExportStorageService : IExportStorageService
{
    private readonly IMinioClient _minioClient;
    private readonly ILogger<MinioExportStorageService> _logger;
    private readonly string _bucketName;

    internal const string TagOwnerId = "ownerId";
    internal const string TagCreatedAt = "createdAt";
    internal const string TagScope = "scope";
    internal const string TagDateFrom = "dateFrom";
    internal const string TagDateTo = "dateTo";
    internal const string TagIncludedResources = "includedResources";
    internal const string TagStatus = "status";

    public const string StatusPending = "pending";
    public const string StatusCompleted = "completed";

    // Characters that are not allowed in tags
    private static readonly Regex DisallowedTagCharRegex =
        new(@"[^a-zA-Z0-9 _.:/=+\-@]", RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));

    // Replaces umlauts and characters that are not allowed. At most 256 characters.
    internal static string SanitizeTagValue(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var v = value
            .Replace("ä", "ae", StringComparison.Ordinal).Replace("Ä", "Ae", StringComparison.Ordinal)
            .Replace("ö", "oe", StringComparison.Ordinal).Replace("Ö", "Oe", StringComparison.Ordinal)
            .Replace("ü", "ue", StringComparison.Ordinal).Replace("Ü", "Ue", StringComparison.Ordinal)
            .Replace("ß", "ss", StringComparison.Ordinal);
        v = DisallowedTagCharRegex.Replace(v, "_");
        return v.Length > 256 ? v[..256] : v;
    }

    // Same as above, but at most 128 characters
    internal static string SanitizeTagKey(string? key)
    {
        if (string.IsNullOrEmpty(key)) return "_";
        var k = key
            .Replace("ä", "ae", StringComparison.Ordinal).Replace("Ä", "Ae", StringComparison.Ordinal)
            .Replace("ö", "oe", StringComparison.Ordinal).Replace("Ö", "Oe", StringComparison.Ordinal)
            .Replace("ü", "ue", StringComparison.Ordinal).Replace("Ü", "Ue", StringComparison.Ordinal)
            .Replace("ß", "ss", StringComparison.Ordinal);
        k = DisallowedTagCharRegex.Replace(k, "_");
        if (string.IsNullOrWhiteSpace(k)) k = "_";
        return k.Length > 128 ? k[..128] : k;
    }

    private static Dictionary<string, string> SanitizeTags(Dictionary<string, string> tags) =>
        tags.ToDictionary(
            kvp => SanitizeTagKey(kvp.Key),
            kvp => SanitizeTagValue(kvp.Value),
            StringComparer.Ordinal);

    public MinioExportStorageService(
        IMinioClient minioClient,
        ILogger<MinioExportStorageService> logger,
        IConfiguration configuration)
    {
        _minioClient = minioClient;
        _logger = logger;
        _bucketName = configuration["SystemExports:BucketName"] ?? "system-exports";
    }

    public async Task EnsureBucketExistsAsync(CancellationToken ct = default)
    {
        try
        {
            var exists = await _minioClient.BucketExistsAsync(
                new BucketExistsArgs().WithBucket(_bucketName), ct).ConfigureAwait(false);

            if (!exists)
            {
                await _minioClient.MakeBucketAsync(
                    new MakeBucketArgs().WithBucket(_bucketName), ct).ConfigureAwait(false);
                _logger.LogInformation("Created MinIO bucket {BucketName}", _bucketName);
            }
        }
        catch (MinioException ex) when (ex.Message.Contains("BucketAlreadyOwnedByYou",
            StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogInformation("MinIO bucket {BucketName} already exists (owned by us)", _bucketName);
        }
    }

    public async Task PutObjectAsync(
        string objectName,
        Stream data,
        long size,
        Dictionary<string, string> tags,
        CancellationToken ct = default)
    {
        await EnsureBucketExistsAsync(ct).ConfigureAwait(false);

        var args = new PutObjectArgs()
            .WithBucket(_bucketName)
            .WithObject(objectName)
            .WithStreamData(data)
            .WithObjectSize(size)
            .WithContentType("application/octet-stream");

        if (tags.Count > 0)
        {
            args = args.WithTagging(Tagging.GetObjectTags(SanitizeTags(tags)));
        }

        await _minioClient.PutObjectAsync(args, ct).ConfigureAwait(false);
        _logger.LogInformation("Uploaded export object {ObjectName} ({Size} bytes) to bucket {BucketName}",
            objectName, size, _bucketName);
    }

    public async Task<Stream> GetObjectStreamAsync(string objectName, CancellationToken ct = default)
    {
        var tcs = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        var args = new GetObjectArgs()
            .WithBucket(_bucketName)
            .WithObject(objectName)
            .WithCallbackStream((stream, _) =>
            {
                // Copied to memory, so that the connection is closed quickly. Very large exports would need a file
                // instead.
                var ms = new MemoryStream();
                stream.CopyTo(ms);
                ms.Position = 0;
                tcs.TrySetResult(ms);
                return Task.CompletedTask;
            });

        await _minioClient.GetObjectAsync(args, ct).ConfigureAwait(false);
        return await tcs.Task.ConfigureAwait(false);
    }

    public async Task<Dictionary<string, string>> GetObjectTagsAsync(string objectName, CancellationToken ct = default)
    {
        try
        {
            var tagging = await _minioClient.GetObjectTagsAsync(
                new GetObjectTagsArgs().WithBucket(_bucketName).WithObject(objectName), ct).ConfigureAwait(false);

            return tagging?.Tags is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(tagging.Tags, StringComparer.Ordinal);
        }
        catch (MinioException ex)
        {
            _logger.LogWarning(ex, "Failed to get tags for object {ObjectName}", objectName);
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    public async Task SetObjectTagsAsync(string objectName, Dictionary<string, string> tags, CancellationToken ct = default)
    {
        await _minioClient.SetObjectTagsAsync(
            new SetObjectTagsArgs()
                .WithBucket(_bucketName)
                .WithObject(objectName)
                .WithTagging(Tagging.GetObjectTags(SanitizeTags(tags))), ct).ConfigureAwait(false);
    }

    public async Task<List<ExportMetaDto>> ListObjectsAsync(string? ownerIdFilter = null, CancellationToken ct = default)
    {
        await EnsureBucketExistsAsync(ct).ConfigureAwait(false);

        var results = new List<ExportMetaDto>();

        var listArgs = new ListObjectsArgs()
            .WithBucket(_bucketName)
            .WithRecursive(false);

        var items = new List<(string Name, long Size, DateTimeOffset LastModified)>();

        await foreach (var item in _minioClient.ListObjectsEnumAsync(listArgs, ct))
        {
            items.Add((item.Key, (long)item.Size, item.LastModifiedDateTime?.ToUniversalTime() ?? DateTimeOffset.UtcNow));
        }

        foreach (var item in items)
        {
            try
            {
                var tags = await GetObjectTagsAsync(item.Name, ct).ConfigureAwait(false);

                var ownerId = tags.GetValueOrDefault(TagOwnerId, string.Empty);

                if (!string.IsNullOrEmpty(ownerIdFilter) &&
                    !string.Equals(ownerId, ownerIdFilter, StringComparison.Ordinal))
                    continue;

                var createdAtStr = tags.GetValueOrDefault(TagCreatedAt, string.Empty);
                _ = DateTimeOffset.TryParse(createdAtStr, out var createdAt);

                results.Add(new ExportMetaDto(
                    ObjectName: item.Name,
                    OwnerId: ownerId,
                    CreatedAt: createdAt == default ? item.LastModified : createdAt,
                    Scope: tags.GetValueOrDefault(TagScope, "groups"),
                    DateFrom: tags.GetValueOrDefault(TagDateFrom),
                    DateTo: tags.GetValueOrDefault(TagDateTo),
                    IncludedResources: tags.GetValueOrDefault(TagIncludedResources, string.Empty),
                    Status: tags.GetValueOrDefault(TagStatus, StatusPending),
                    ObjectSize: item.Size
                ));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read tags for export object {Name}", item.Name);
            }
        }

        return results;
    }

    public async Task DeleteObjectAsync(string objectName, CancellationToken ct = default)
    {
        await _minioClient.RemoveObjectAsync(
            new RemoveObjectArgs().WithBucket(_bucketName).WithObject(objectName), ct).ConfigureAwait(false);
        _logger.LogInformation("Deleted export object {ObjectName} from bucket {BucketName}", objectName, _bucketName);
    }

    public async Task<long?> GetObjectSizeAsync(string objectName, CancellationToken ct = default)
    {
        try
        {
            var stat = await _minioClient.StatObjectAsync(
                new StatObjectArgs().WithBucket(_bucketName).WithObject(objectName), ct).ConfigureAwait(false);
            return stat.Size;
        }
        catch (MinioException ex)
        {
            _logger.LogWarning(ex, "Failed to stat object {ObjectName}", objectName);
            return null;
        }
    }
}
