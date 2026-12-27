namespace API.Data.Encryption;

// Settings of the encryption, exactly one row.
public class ServerConfig
{
    public Guid Id { get; set; }

    // Random id of the server, created at the first start.
    public int ServerDeviceId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

