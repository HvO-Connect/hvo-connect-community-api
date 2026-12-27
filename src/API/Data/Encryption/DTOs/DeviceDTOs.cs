namespace API.Data.Encryption.DTOs;
public record RegisterDeviceRequest
{
    public string? DeviceName { get; init; }
    public required int DeviceId { get; init; }
    public required int RegistrationId { get; init; }
    public required string IdentityPublicKey { get; init; }
    public required SignedPreKeyRequest SignedPreKey { get; init; }
    public required IList<PreKeyRequest> PreKeys { get; init; }
}
public record SignedPreKeyRequest
{
    public required int KeyId { get; init; }
    public required string PublicKey { get; init; }
    public required string Signature { get; init; }
    // Only set for the device of the server. It is never returned.
    public string? PrivateKey { get; init; }
}
public record PreKeyRequest
{
    public required int KeyId { get; init; }
    public required string PublicKey { get; init; }
}
public record RegisterDeviceResponse
{
    public required Guid Id { get; init; }
    public required int DeviceId { get; init; }
    public required int PreKeysStored { get; init; }
    public required DateTimeOffset RegisteredAt { get; init; }
    public Guid? ServerUserId { get; init; }
    public int? ServerDeviceId { get; init; }
}
public record PreKeyBundleResponse
{
    public required Guid UserId { get; init; }
    public required int DeviceId { get; init; }
    public required int RegistrationId { get; init; }
    public required string IdentityPublicKey { get; init; }
    public required int SignedPreKeyId { get; init; }
    public required string SignedPreKeyPublic { get; init; }
    public required string SignedPreKeySignature { get; init; }
    public int? PreKeyId { get; init; }
    public string? PreKeyPublic { get; init; }
}
public record ReplenishPreKeysRequest
{
    public required Guid DeviceId { get; init; }
    public required IList<PreKeyRequest> PreKeys { get; init; }
}
public record DeviceSummary
{
    public required Guid Id { get; init; }
    public required int DeviceId { get; init; }
    public string? DeviceName { get; init; }
    public required DateTimeOffset RegisteredAt { get; init; }
    public required DateTimeOffset LastActivityAt { get; init; }
    public required bool IsActive { get; init; }
    public required int AvailablePreKeys { get; init; }
}
