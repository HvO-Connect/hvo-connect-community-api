namespace API.Data.Encryption;
public class PreKeyEntity
{
    public Guid Id { get; set; }
    public Guid DeviceEntityId { get; set; }
    public DeviceEntity Device { get; set; } = null!;
    public int PreKeyId { get; set; }
    public string PublicKey { get; set; } = null!;
    // Only set for the device of the server.
    public string? PrivateKey { get; set; }
    public bool IsUsed { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
}
