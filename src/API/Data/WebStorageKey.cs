namespace API.Data;

// Key that the web app uses to encrypt its local database. One per user, and stored only encrypted with the main key
// of the server.
public class WebStorageKey : ITrackable
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public UserEntity? User { get; set; }

    // Increased when the key changes, so that the app does not decrypt old data with the wrong key.
    public int KeyId { get; set; } = 1;

    // Nonce (12), tag (16) and encrypted key (32), AES-256-GCM. Never store or log it in plain text.
    public byte[] EncryptedKey { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
