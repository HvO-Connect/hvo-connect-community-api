using API.Models;

namespace API.Services.Export;

public interface IExportStorageService
{
    Task EnsureBucketExistsAsync(CancellationToken ct = default);

    Task PutObjectAsync(
        string objectName,
        Stream data,
        long size,
        Dictionary<string, string> tags,
        CancellationToken ct = default);

    // The caller must close the stream.
    Task<Stream> GetObjectStreamAsync(string objectName, CancellationToken ct = default);

    Task<Dictionary<string, string>> GetObjectTagsAsync(string objectName, CancellationToken ct = default);

    Task SetObjectTagsAsync(string objectName, Dictionary<string, string> tags, CancellationToken ct = default);

    Task<List<ExportMetaDto>> ListObjectsAsync(string? ownerIdFilter = null, CancellationToken ct = default);

    Task DeleteObjectAsync(string objectName, CancellationToken ct = default);

    Task<long?> GetObjectSizeAsync(string objectName, CancellationToken ct = default);
}
