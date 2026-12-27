using System.Security.Cryptography;
using System.Text;
using API.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace API.Services.WebStorage;

public class WebStorageKeyOptions
{
    public const string SectionName = "WebStorageKey";

    // Main key of the server (32 bytes as Base64), only from WebStorageKey__MasterKey, never from the database.
    public string? MasterKey { get; set; }

    public bool TryGetMasterKey(out byte[] masterKey)
    {
        masterKey = [];
        if (string.IsNullOrWhiteSpace(MasterKey))
        {
            return false;
        }

        var buffer = new byte[WebStorageKeyService.KeySize];
        if (!Convert.TryFromBase64String(MasterKey.Trim(), buffer, out var written) || written != buffer.Length)
        {
            return false;
        }

        masterKey = buffer;
        return true;
    }
}

public record WebStorageKeyMaterial(int KeyId, byte[] Key);

public interface IWebStorageKeyService
{
    bool IsConfigured { get; }

    // Creates the key on the first request.
    Task<WebStorageKeyMaterial> GetOrCreateAsync(Guid userId, CancellationToken cancellationToken);
}

public class WebStorageKeyService : IWebStorageKeyService
{
    internal const int KeySize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly ApplicationDbContext _dbContext;
    private readonly byte[]? _masterKey;

    public WebStorageKeyService(ApplicationDbContext dbContext, IOptions<WebStorageKeyOptions> options)
    {
        _dbContext = dbContext;
        // Wrong values already stop the start of the server.
        _masterKey = options.Value.TryGetMasterKey(out var masterKey) ? masterKey : null;
    }

    public bool IsConfigured => _masterKey is not null;

    public async Task<WebStorageKeyMaterial> GetOrCreateAsync(Guid userId, CancellationToken cancellationToken)
    {
        var masterKey = _masterKey ?? throw new InvalidOperationException("WebStorageKey:MasterKey is not configured.");

        var existing = await _dbContext.WebStorageKeys.AsNoTracking()
            .FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);
        if (existing is not null)
        {
            return new WebStorageKeyMaterial(existing.KeyId, Decrypt(masterKey, existing));
        }

        var entity = new WebStorageKey { UserId = userId, KeyId = 1 };
        var key = RandomNumberGenerator.GetBytes(KeySize);
        entity.EncryptedKey = Encrypt(masterKey, entity, key);
        _dbContext.WebStorageKeys.Add(entity);

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
            return new WebStorageKeyMaterial(entity.KeyId, key);
        }
        catch (DbUpdateException)
        {
            // Two tabs asked at the same time, so use the key of the faster one.
            _dbContext.Entry(entity).State = EntityState.Detached;
            CryptographicOperations.ZeroMemory(key);
            var winner = await _dbContext.WebStorageKeys.AsNoTracking()
                .FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);
            if (winner is null)
            {
                throw;
            }

            return new WebStorageKeyMaterial(winner.KeyId, Decrypt(masterKey, winner));
        }
    }

    // Binds the key to the user and version, so that it can't be used for another user.
    private static byte[] AssociatedData(WebStorageKey entity) =>
        Encoding.UTF8.GetBytes($"hvo-web-storage-key|{entity.UserId:N}|{entity.KeyId}");

    private static byte[] Encrypt(byte[] masterKey, WebStorageKey entity, byte[] key)
    {
        var result = new byte[NonceSize + TagSize + key.Length];
        var nonce = result.AsSpan(0, NonceSize);
        var tag = result.AsSpan(NonceSize, TagSize);
        var ciphertext = result.AsSpan(NonceSize + TagSize);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(masterKey, TagSize);
        aes.Encrypt(nonce, key, ciphertext, tag, AssociatedData(entity));
        return result;
    }

    private static byte[] Decrypt(byte[] masterKey, WebStorageKey entity)
    {
        var data = entity.EncryptedKey;
        if (data.Length != NonceSize + TagSize + KeySize)
        {
            throw new CryptographicException("Stored web storage key has an unexpected length.");
        }

        var key = new byte[KeySize];
        using var aes = new AesGcm(masterKey, TagSize);
        aes.Decrypt(data.AsSpan(0, NonceSize), data.AsSpan(NonceSize + TagSize), data.AsSpan(NonceSize, TagSize),
            key, AssociatedData(entity));
        return key;
    }

}
