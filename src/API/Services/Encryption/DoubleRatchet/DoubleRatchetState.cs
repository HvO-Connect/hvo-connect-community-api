namespace API.Services.Encryption.DoubleRatchet;

// State of a session, stored as JSON in SessionEntity.SessionRecord. All keys are Base64.
// The names follow https://signal.org/docs/specifications/doubleratchet/
public sealed class DoubleRatchetState
{
    // Own public key (P-256, 64 bytes)
    public string DHSPublic { get; set; } = string.Empty;

    // Own private key (P-256, 32 bytes)
    public string DHSPrivate { get; set; } = string.Empty;

    // Public key of the other side. Null until the first message arrives.
    public string? DHR { get; set; }

    // Root key
    public string RK { get; set; } = string.Empty;

    // Sending chain key. Null for a new receiver.
    public string? CKs { get; set; }

    // Receiving chain key. Null for a new sender.
    public string? CKr { get; set; }

    // Messages sent in the current chain
    public int Ns { get; set; }

    // Messages received in the current chain
    public int Nr { get; set; }

    // Messages sent in the previous chain
    public int PN { get; set; }

    // Keys of skipped messages. The name is "<DHR>:<message number>".
    public Dictionary<string, string> MKSkipped { get; set; } = [];

    // Limits the memory used for skipped messages.
    public const int MaxSkip = 1000;

}
