namespace API.Services.Sharing;

// Storage for the encrypted files. The interface allows tests without MinIO.
public interface IShareObjectStore
{
    Task PutAsync(string key, byte[] content, CancellationToken ct);

    // Null if the file is missing or empty
    Task<byte[]?> GetAsync(string key, CancellationToken ct);

    // False if not everything could be deleted
    Task<bool> DeleteAllVersionsAsync(string key);
}
