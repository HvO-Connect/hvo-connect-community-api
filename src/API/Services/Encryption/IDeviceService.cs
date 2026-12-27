using API.Data.Encryption;
using API.Data.Encryption.DTOs;
namespace API.Services.Encryption;
public interface IDeviceService
{
    Task<RegisterDeviceResponse> RegisterDeviceAsync(Guid userId, RegisterDeviceRequest request, CancellationToken cancellationToken = default);
    Task<bool> DeleteDeviceAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken = default);
    Task<IList<DeviceSummary>> GetUserDevicesAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<PreKeyBundleResponse?> GetPreKeyBundleAsync(Guid userId, int? deviceId = null, CancellationToken cancellationToken = default);
    Task<int> ReplenishPreKeysAsync(Guid userId, ReplenishPreKeysRequest request, CancellationToken cancellationToken = default);
    Task UpdateDeviceActivityAsync(Guid deviceId, CancellationToken cancellationToken = default);
    Task<int> GetAvailablePreKeyCountAsync(Guid deviceId, CancellationToken cancellationToken = default);
    Task<int> CleanupInactiveDevicesAsync(int retentionDays, CancellationToken cancellationToken = default);
    // The private key is only available for devices of the server.
    Task<(string? PublicKey, string? PrivateKey)> GetSignedPreKeyAsync(Guid deviceEntityId, CancellationToken cancellationToken = default);

    // Also finds used keys, because they are needed for decryption.
    Task<string?> GetPreKeyPublicAsync(Guid deviceEntityId, int preKeyId, CancellationToken cancellationToken = default);

    // Only for devices of the server
    Task<string?> GetPreKeyPrivateKeyAsync(Guid deviceEntityId, int preKeyId, CancellationToken cancellationToken = default);

    // The private key is only available for devices of the server.
    Task<(string? PublicKey, string? PrivateKey)> GetIdentityKeyAsync(Guid deviceEntityId, CancellationToken cancellationToken = default);

    // Creates a Curve25519 key pair for Signal, as Base64.
    (string PublicKeyBase64, string PrivateKeyBase64) GenerateKeyPair();

    // Creates several one-time keys for Signal, as Base64.
    List<(int KeyId, string PublicKey, string PrivateKey)> GenerateOneTimePreKeys(int count);
}
