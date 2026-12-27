namespace API.Data.Encryption.DTOs;

// A first message that was sent as binary data. The other values come from the headers.
public sealed class BinaryPreKeyEnvelope
{
    public required byte[] RawBytes { get; init; }

    public int MessageType { get; init; }

    public Guid SenderId { get; init; }

    public int SenderDeviceId { get; init; }

    public Guid RecipientId { get; init; }

    public int RecipientDeviceId { get; init; }
}

