namespace API.Services.Encryption.DoubleRatchet;

public interface IDoubleRatchetService
{
    // Creates a P-256 key pair: public key 64 bytes, private key 32 bytes.
    (byte[] PublicKey, byte[] PrivateKey) GenerateDHKeyPair();

    // Shared secret of the own private key and the other public key (32 bytes)
    byte[] ComputeDH(byte[] ourPrivateKey, byte[] ourPublicKey, byte[] theirPublicKey);

    // Starts a session as the sender ("Alice" in the specification).
    DoubleRatchetState InitializeSender(byte[] sharedSecret, byte[] recipientRatchetPublicKey);

    // Starts a session as the receiver ("Bob" in the specification). The returned public key is sent to the sender.
    (DoubleRatchetState State, byte[] RatchetPublicKey) InitializeReceiver(
        byte[] sharedSecret,
        byte[]? existingPublicKey = null,
        byte[]? existingPrivateKey = null);

    // Returns the new state and the message as Base64.
    (DoubleRatchetState NewState, string EncodedMessage) Encrypt(DoubleRatchetState state, string plaintext);

    // Returns the new state and the text. If the check fails, the state is unchanged and the text is null.
    (DoubleRatchetState NewState, string? Plaintext) Decrypt(DoubleRatchetState state, string encodedMessage);
}
