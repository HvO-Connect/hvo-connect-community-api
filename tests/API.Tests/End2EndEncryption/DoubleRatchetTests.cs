using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using API.Services.Encryption.DoubleRatchet;

namespace API.Tests.End2EndEncryption;

public class DoubleRatchetTests
{
    private readonly DoubleRatchetService _service = new();

    [Fact]
    public void GenerateDHKeyPair_ReturnsCorrectLengths()
    {
        var (pub, priv) = _service.GenerateDHKeyPair();

        Assert.Equal(64, pub.Length);
        Assert.Equal(32, priv.Length);
    }

    [Fact]
    public void GenerateDHKeyPair_TwoCallsReturnDifferentKeys()
    {
        var (pub1, priv1) = _service.GenerateDHKeyPair();
        var (pub2, priv2) = _service.GenerateDHKeyPair();

        Assert.False(pub1.SequenceEqual(pub2), "Public keys should differ between calls");
        Assert.False(priv1.SequenceEqual(priv2), "Private keys should differ between calls");
    }

    [Fact]
    public void ComputeDH_BothSidesProduceSameSecret()
    {
        var (alicePub, alicePriv) = _service.GenerateDHKeyPair();
        var (bobPub, bobPriv) = _service.GenerateDHKeyPair();

        var secretAlice = _service.ComputeDH(alicePriv, alicePub, bobPub);
        var secretBob = _service.ComputeDH(bobPriv, bobPub, alicePub);

        Assert.Equal(secretAlice, secretBob);
    }

    [Fact]
    public void ComputeDH_Returns32Bytes()
    {
        var (alicePub, alicePriv) = _service.GenerateDHKeyPair();
        var (bobPub, _) = _service.GenerateDHKeyPair();

        var secret = _service.ComputeDH(alicePriv, alicePub, bobPub);
        Assert.Equal(32, secret.Length);
    }

    [Fact]
    public void ComputeDH_DifferentKeysProduceDifferentSecrets()
    {
        var (alicePub, alicePriv) = _service.GenerateDHKeyPair();
        var (bobPub, bobPriv) = _service.GenerateDHKeyPair();
        var (evePub, _) = _service.GenerateDHKeyPair();

        var secret = _service.ComputeDH(alicePriv, alicePub, bobPub);
        var otherSecret = _service.ComputeDH(alicePriv, alicePub, evePub);

        Assert.False(secret.SequenceEqual(otherSecret));
    }

    [Fact]
    public void InitializeSender_ProducesValidState()
    {
        var (recipientPub, _) = _service.GenerateDHKeyPair();
        var sharedSecret = RandomNumberGenerator.GetBytes(32);

        var state = _service.InitializeSender(sharedSecret, recipientPub);

        Assert.NotEmpty(state.DHSPublic);
        Assert.NotEmpty(state.DHSPrivate);
        Assert.NotEmpty(state.RK);
        Assert.NotNull(state.CKs);
        Assert.Null(state.CKr);
        Assert.Equal(0, state.Ns);
        Assert.Equal(0, state.Nr);
        Assert.Equal(0, state.PN);
    }

    [Fact]
    public void InitializeReceiver_ProducesValidState()
    {
        var sharedSecret = RandomNumberGenerator.GetBytes(32);

        var (state, ratchetPub) = _service.InitializeReceiver(sharedSecret);

        Assert.NotEmpty(state.DHSPublic);
        Assert.NotEmpty(state.DHSPrivate);
        Assert.NotEmpty(state.RK);
        Assert.Null(state.CKs);
        Assert.Null(state.CKr);
        Assert.Equal(64, ratchetPub.Length);
    }

    [Fact]
    public void InitializeReceiver_WithExistingKeyPair_UsesSuppliedKeys()
    {
        var sharedSecret = RandomNumberGenerator.GetBytes(32);
        var (existingPub, existingPriv) = _service.GenerateDHKeyPair();

        var (state, ratchetPub) = _service.InitializeReceiver(sharedSecret, existingPub, existingPriv);

        Assert.Equal(Convert.ToBase64String(existingPub), state.DHSPublic);
        Assert.Equal(Convert.ToBase64String(existingPriv), state.DHSPrivate);
        Assert.Equal(existingPub, ratchetPub);
    }

    [Fact]
    public void InitializeReceiver_WithExistingKeyPair_EnablesCorrectDHRatchet()
    {
        // The server starts with the public key of the device, so the device must use the same key pair.
        var sharedSecret = RandomNumberGenerator.GetBytes(32);
        var (spkPub, spkPriv) = _service.GenerateDHKeyPair();

        var senderState = _service.InitializeSender(sharedSecret, spkPub);

        var (receiverState, _) = _service.InitializeReceiver(sharedSecret, spkPub, spkPriv);

        var (_, encoded) = _service.Encrypt(senderState, "Symmetric ratchet test");

        var (_, plaintext) = _service.Decrypt(receiverState, encoded);
        Assert.Equal("Symmetric ratchet test", plaintext);
    }

    [Fact]
    public void Encrypt_Decrypt_RoundTrip_Succeeds()
    {
        var (senderState, receiverState) = CreateSymmetricSession();

        var (newSenderState, encoded) = _service.Encrypt(senderState, "Hello, World!");
        var (newReceiverState, plaintext) = _service.Decrypt(receiverState, encoded);

        Assert.Equal("Hello, World!", plaintext);
        Assert.NotNull(newSenderState);
        Assert.NotNull(newReceiverState);
    }

    [Fact]
    public void Encrypt_ProducesNonDeterministicOutput()
    {
        var (senderState, _) = CreateSymmetricSession();

        var (state1, encoded1) = _service.Encrypt(senderState, "Same plaintext");
        var (_, encoded2) = _service.Encrypt(state1, "Same plaintext");

        // Always different, because the nonce is random
        Assert.NotEqual(encoded1, encoded2);
    }

    [Fact]
    public void Encrypt_AdvancesSendingCounter()
    {
        var (senderState, _) = CreateSymmetricSession();

        var (state1, _) = _service.Encrypt(senderState, "msg1");
        var (state2, _) = _service.Encrypt(state1, "msg2");

        Assert.Equal(1, state1.Ns);
        Assert.Equal(2, state2.Ns);
    }

    [Fact]
    public void Decrypt_AdvancesReceivingCounter()
    {
        var (senderState, receiverState) = CreateSymmetricSession();

        var (s1, enc1) = _service.Encrypt(senderState, "msg1");
        var (s2, enc2) = _service.Encrypt(s1, "msg2");

        var (r1, _) = _service.Decrypt(receiverState, enc1);
        var (r2, _) = _service.Decrypt(r1, enc2);

        Assert.Equal(1, r1.Nr);
        Assert.Equal(2, r2.Nr);
    }

    [Fact]
    public void MultipleMessages_AllDecryptCorrectly()
    {
        var (senderState, receiverState) = CreateSymmetricSession();
        var messages = new[] { "First", "Second", "Third", "Fourth", "Fifth" };
        var encoded = new List<string>();

        var state = senderState;
        foreach (var msg in messages)
        {
            var (newState, enc) = _service.Encrypt(state, msg);
            state = newState;
            encoded.Add(enc);
        }

        var rState = receiverState;
        for (var i = 0; i < messages.Length; i++)
        {
            var (newRState, plaintext) = _service.Decrypt(rState, encoded[i]);
            rState = newRState;
            Assert.Equal(messages[i], plaintext);
        }
    }

    [Fact]
    public void ForwardSecrecy_EachMessageUsesUniqueKey()
    {
        var (senderState, _) = CreateSymmetricSession();

        var (s1, enc1) = _service.Encrypt(senderState, "msg1");
        var (_, enc2) = _service.Encrypt(s1, "msg2");

        Assert.NotEqual(enc1, enc2);
    }

    [Fact]
    public void OutOfOrder_LaterMessageDecryptsFirst_EarlierDecryptsFromCache()
    {
        var (senderState, receiverState) = CreateSymmetricSession();

        var (s1, enc1) = _service.Encrypt(senderState, "First");
        var (s2, enc2) = _service.Encrypt(s1, "Second");
        var (_, enc3) = _service.Encrypt(s2, "Third");

        var (r1, pt2) = _service.Decrypt(receiverState, enc2);
        Assert.Equal("Second", pt2);
        Assert.Single(r1.MKSkipped);

        var (r2, pt1) = _service.Decrypt(r1, enc1);
        Assert.Equal("First", pt1);
        Assert.Empty(r2.MKSkipped);   // The stored key is only used once.

        var (_, pt3) = _service.Decrypt(r2, enc3);
        Assert.Equal("Third", pt3);
    }

    [Fact]
    public void DHRatchet_BidirectionalExchange_AllMessagesDecryptCorrectly()
    {
        var (alicePub, alicePriv) = _service.GenerateDHKeyPair();
        var sharedSecret = RandomNumberGenerator.GetBytes(32);

        var (bobState, bobRatchetPub) = _service.InitializeReceiver(sharedSecret);

        var aliceState = _service.InitializeSender(sharedSecret, bobRatchetPub);

        var (aliceState2, enc1) = _service.Encrypt(aliceState, "Alice→Bob: Hello");
        var (bobState2, pt1) = _service.Decrypt(bobState, enc1);
        Assert.Equal("Alice→Bob: Hello", pt1);

        Assert.NotNull(bobState2.CKs);
        var (bobState3, enc2) = _service.Encrypt(bobState2, "Bob→Alice: Hi!");

        var (aliceState3, pt2) = _service.Decrypt(aliceState2, enc2);
        Assert.Equal("Bob→Alice: Hi!", pt2);

        var (aliceState4, enc3) = _service.Encrypt(aliceState3, "Alice→Bob: How are you?");
        var (_, pt3) = _service.Decrypt(bobState3, enc3);
        Assert.Equal("Alice→Bob: How are you?", pt3);
    }

    [Fact]
    public void SenderChainKey_ChangesAfterEachEncrypt()
    {
        var (senderState, _) = CreateSymmetricSession();

        var cksBefore = senderState.CKs;
        var (newState, _) = _service.Encrypt(senderState, "test");

        Assert.NotEqual(cksBefore, newState.CKs);
    }

    [Fact]
    public void ReceiverChainKey_ChangesAfterEachDecrypt()
    {
        var (senderState, receiverState) = CreateSymmetricSession();

        var (_, enc) = _service.Encrypt(senderState, "test");
        var ckrBefore = receiverState.CKr;
        var (newState, _) = _service.Decrypt(receiverState, enc);

        Assert.NotEqual(ckrBefore, newState.CKr);
    }

    [Fact]
    public void Encrypt_WithNullState_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => _service.Encrypt(null!, "test"));
    }

    [Fact]
    public void Decrypt_WithNullState_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => _service.Decrypt(null!, "test"));
    }

    [Fact]
    public void Encrypt_WithNoCKs_ThrowsInvalidOperationException()
    {
        var (state, _) = _service.InitializeReceiver(RandomNumberGenerator.GetBytes(32));
        Assert.Throws<InvalidOperationException>(() => _service.Encrypt(state, "test"));
    }

    [Fact]
    public void Decrypt_WithInvalidBase64_ThrowsCryptographicException()
    {
        // Broken messages must throw an exception.
        var (_, receiverState) = CreateSymmetricSession();

        Assert.Throws<CryptographicException>(
            () => _service.Decrypt(receiverState, "not-valid-base64!!!"));
    }

    [Fact]
    public void Decrypt_WithTamperedCiphertext_ThrowsCryptographicException()
    {
        // Without the last characters, the message is no longer valid JSON.
        var (senderState, receiverState) = CreateSymmetricSession();

        var (_, enc) = _service.Encrypt(senderState, "Secret");
        var tampered = enc[..^4] + "ZZZZ";

        Assert.Throws<CryptographicException>(
            () => _service.Decrypt(receiverState, tampered));
    }

    [Fact]
    public void Decrypt_WithWrongSession_ReturnsNullPlaintext()
    {
        var (senderState1, _) = CreateSymmetricSession();
        var (_, receiverState2) = CreateSymmetricSession();

        var (_, enc) = _service.Encrypt(senderState1, "Secret");

        var (_, plaintext) = _service.Decrypt(receiverState2, enc);
        Assert.Null(plaintext);
    }

    [Fact]
    public void State_CanBeSerializedAndDeserialized()
    {
        var (senderState, _) = CreateSymmetricSession();
        var (advancedState, _) = _service.Encrypt(senderState, "test");

        var json = JsonSerializer.Serialize(advancedState, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        });

        var restored = JsonSerializer.Deserialize<DoubleRatchetState>(json, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        });

        Assert.NotNull(restored);
        Assert.Equal(advancedState.DHSPublic, restored!.DHSPublic);
        Assert.Equal(advancedState.RK, restored.RK);
        Assert.Equal(advancedState.CKs, restored.CKs);
        Assert.Equal(advancedState.Ns, restored.Ns);
    }

    [Fact]
    public void Decrypt_AfterStateRestoreFromJson_Succeeds()
    {
        var (senderState, receiverState) = CreateSymmetricSession();

        var (newSender, enc) = _service.Encrypt(senderState, "Persisted");

        var json = JsonSerializer.Serialize(receiverState, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        });
        var restoredReceiver = JsonSerializer.Deserialize<DoubleRatchetState>(json, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        })!;

        var (_, plaintext) = _service.Decrypt(restoredReceiver, enc);
        Assert.Equal("Persisted", plaintext);
    }

    private (DoubleRatchetState SenderState, DoubleRatchetState ReceiverState) CreateSymmetricSession()
    {
        var sharedSecret = RandomNumberGenerator.GetBytes(32);

        var (receiverState, bobRatchetPub) = _service.InitializeReceiver(sharedSecret);

        var senderState = _service.InitializeSender(sharedSecret, bobRatchetPub);

        return (senderState, receiverState);
    }
}
