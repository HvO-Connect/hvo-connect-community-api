namespace API.Data.Encryption;
public class SessionEntity : ITrackable
{
    public Guid Id { get; set; }
    public Guid LocalDeviceId { get; set; }
    public DeviceEntity LocalDevice { get; set; } = null!;
    public Guid RemoteUserId { get; set; }
    public int RemoteDeviceId { get; set; }
    public string SessionRecord { get; set; } = null!;
    public int Version { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset LastUsedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
