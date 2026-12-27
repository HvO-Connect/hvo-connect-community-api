namespace API.Data.Encryption;
public class DeviceEntity : ITrackable
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public UserEntity User { get; set; } = null!;
    public int DeviceId { get; set; }
    public string? DeviceName { get; set; }
    public int RegistrationId { get; set; }
    public string IdentityPublicKey { get; set; } = null!;
    public string SignedPreKeyPublic { get; set; } = null!;
    public int SignedPreKeyId { get; set; }
    public string SignedPreKeySignature { get; set; } = null!;
    // Only set for the device of the server. It is never returned.
    public string? SignedPreKeyPrivate { get; set; }
    // Only set for the device of the server. It is never returned.
    public string? IdentityPrivateKey { get; set; }
    public DateTimeOffset SignedPreKeyCreatedAt { get; set; }
    public virtual ICollection<PreKeyEntity> PreKeys { get; set; } = new List<PreKeyEntity>();
    public ICollection<SessionEntity> Sessions { get; set; } = new List<SessionEntity>();
    public DateTimeOffset LastActivityAt { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
