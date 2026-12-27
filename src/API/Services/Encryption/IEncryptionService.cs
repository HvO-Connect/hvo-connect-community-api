using API.Data.Encryption.DTOs;

namespace API.Services.Encryption;

// End-to-end encryption between the server and a device. Every pair of devices has its own session.
public interface IEncryptionService
{
    // Returns null if the message can't be decrypted. Plain Base64 is rejected.
    Task<string?> DecryptAsync(EncryptedEnvelope envelope, Guid? deviceOwnerId = null, CancellationToken cancellationToken = default);

    // Starts a session with the registered keys of the device if there is none.
    // If this is not possible, the result has Success = false. It never falls back to Base64.
    Task<EncryptedResponse> EncryptAsync(Guid recipientUserId, int recipientDeviceId, string plaintext, Guid? deviceOwnerId = null, CancellationToken cancellationToken = default);

    // Checks if a response to this device can be encrypted.
    Task<bool> CanEncryptAsync(Guid recipientUserId, int recipientDeviceId, Guid? deviceOwnerId = null, CancellationToken cancellationToken = default);

    Task<bool> HasActiveSessionAsync(Guid userId, int deviceId, CancellationToken cancellationToken = default);

    // 0 if the server has no device yet
    int GetServerDeviceId();
}
