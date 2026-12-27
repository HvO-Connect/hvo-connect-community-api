namespace API.Data.Encryption;
public class IdentityKeyEntity : ITrackable
{
    public Guid Id { get; set; }
    public Guid LocalUserId { get; set; }
    public UserEntity LocalUser { get; set; } = null!;
    public Guid RemoteUserId { get; set; }
    public string IdentityPublicKey { get; set; } = null!;
    public TrustLevel TrustLevel { get; set; } = TrustLevel.Untrusted;
    public DateTimeOffset FirstSeenAt { get; set; }
    public DateTimeOffset? VerifiedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
public enum TrustLevel
{
    Compromised = -1,
    Untrusted = 0,
    TrustedOnFirstUse = 1,
    Verified = 2
}
