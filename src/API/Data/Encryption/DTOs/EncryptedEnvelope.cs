namespace API.Data.Encryption.DTOs;
public record EncryptedEnvelope
{
    public required Guid SenderId { get; init; }
    public required int SenderDeviceId { get; init; }
    public required Guid RecipientId { get; init; }
    public required int RecipientDeviceId { get; init; }
    public required int MessageType { get; init; }
    public required string Ciphertext { get; init; }
    public required DateTimeOffset Timestamp { get; init; }
    public int? SessionVersion { get; init; }
}
public record EncryptedResponse
{
    public required bool Success { get; init; }
    public required string Payload { get; init; }
    public string? Error { get; init; }
    public required int MessageType { get; init; }
    public required int ServerDeviceId { get; init; }
}
