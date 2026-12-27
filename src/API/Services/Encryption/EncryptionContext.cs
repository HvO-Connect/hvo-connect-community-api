namespace API.Services.Encryption;

// Input for EncryptionService.ValidateEncryptionState, which does all checks in one place.
public record EncryptionContext
{
    // "encrypt" or "decrypt"
    public required string Operation { get; init; }

    // A session with the other device exists.
    public bool HasSession { get; init; }

    // Keys to start a new session were available.
    public bool HasPreKeyBundle { get; init; }

    // The device of the server exists.
    public bool HasServerDevice { get; init; }

    // False for the old Base64 format
    public bool IsDraSession { get; init; }

    // Base64 instead of real encryption
    public bool IsBase64Payload { get; init; }

    // False if encrypting or decrypting returned nothing.
    public bool ChainKeyRotationSucceeded { get; init; } = true;

    // ChainKeyRotationSucceeded is only checked if this is true.
    public bool ChainKeyRotationAttempted { get; init; }

    // 1 = first message, 2 = normal message, 0 = not used
    public int MessageType { get; init; }
}
