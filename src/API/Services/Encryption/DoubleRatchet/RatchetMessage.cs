namespace API.Services.Encryption.DoubleRatchet;

// An encrypted message with its header, stored as JSON in Base64. All binary values are Base64.
public sealed class RatchetMessage
{
    // Public key of the sender (P-256, 64 bytes)
    public string DH { get; set; } = string.Empty;

    // Number of the message in the chain
    public int N { get; set; }

    // Length of the previous chain
    public int PN { get; set; }

    public string Ciphertext { get; set; } = string.Empty;

    // 12 bytes
    public string Nonce { get; set; } = string.Empty;

    // 16 bytes
    public string Tag { get; set; } = string.Empty;
}

// First message of a session. With BaseKey, the receiver can calculate the shared secret.
public sealed class PreKeyRatchetMessage
{
    // Public key of the sender, only used to start the session (P-256, 64 bytes)
    public string BaseKey { get; set; } = string.Empty;

    public RatchetMessage Message { get; set; } = null!;
}
