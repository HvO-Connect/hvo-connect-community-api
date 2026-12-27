using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace API.Services.Encryption.DoubleRatchet;

// Double Ratchet: every message has its own key, so a stolen key does not open older or later messages.
// Uses P-256, HKDF-SHA256, HMAC-SHA256 and AES-256-GCM. See https://signal.org/docs/specifications/doubleratchet/
public sealed class DoubleRatchetService : IDoubleRatchetService
{
    // Changing this text makes all sessions unreadable.
    private static readonly byte[] s_kdfRatchetInfo = "HvO-WhisperRatchet"u8.ToArray();

    private static readonly byte[] s_messageKeyInput = [0x01];
    private static readonly byte[] s_chainKeyInput = [0x02];

    private const int AesKeySize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private const int PublicKeySize = 64;   // X and Y, 32 bytes each
    private const int PrivateKeySize = 32;

    // DER prefix of a P-256 public key. Importing keys this way also works on Windows.
    private static readonly byte[] s_p256SpkiPrefix =
    [
        0x30, 0x59,
          0x30, 0x13,
            0x06, 0x07,                     // OID ecPublicKey
              0x2A, 0x86, 0x48, 0xCE, 0x3D, 0x02, 0x01,
            0x06, 0x08,                     // OID prime256v1
              0x2A, 0x86, 0x48, 0xCE, 0x3D, 0x03, 0x01, 0x07,
          0x03, 0x42, 0x00,
            0x04,                           // Uncompressed point
    ];

    private static readonly JsonSerializerOptions s_jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public (byte[] PublicKey, byte[] PrivateKey) GenerateDHKeyPair()
    {
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return ExportRawKeyPair(ecdh);
    }

    public byte[] ComputeDH(byte[] ourPrivateKey, byte[] ourPublicKey, byte[] theirPublicKey)
    {
        using var ourKey = ImportRawKeyPair(ourPrivateKey, ourPublicKey);
        using var theirKey = ImportRawPublicKey(theirPublicKey);
        // Gives the same result on Windows and Linux.
        return ourKey.DeriveKeyFromHash(theirKey.PublicKey, HashAlgorithmName.SHA256, null, null);
    }

    public DoubleRatchetState InitializeSender(byte[] sharedSecret, byte[] recipientRatchetPublicKey)
    {
        ArgumentNullException.ThrowIfNull(sharedSecret);
        ArgumentNullException.ThrowIfNull(recipientRatchetPublicKey);

        var (dhsPub, dhsPriv) = GenerateDHKeyPair();
        var dhOutput = ComputeDH(dhsPriv, dhsPub, recipientRatchetPublicKey);
        var (rk, cks) = KdfRootKey(sharedSecret, dhOutput);

        return new DoubleRatchetState
        {
            DHSPublic = Convert.ToBase64String(dhsPub),
            DHSPrivate = Convert.ToBase64String(dhsPriv),
            DHR = Convert.ToBase64String(recipientRatchetPublicKey),
            RK = Convert.ToBase64String(rk),
            CKs = Convert.ToBase64String(cks),
            CKr = null,
            Ns = 0,
            Nr = 0,
            PN = 0,
        };
    }

    public (DoubleRatchetState State, byte[] RatchetPublicKey) InitializeReceiver(
        byte[] sharedSecret,
        byte[]? existingPublicKey = null,
        byte[]? existingPrivateKey = null)
    {
        ArgumentNullException.ThrowIfNull(sharedSecret);

        byte[] dhsPub;
        byte[] dhsPriv;

        if (existingPublicKey is { Length: PublicKeySize } && existingPrivateKey is { Length: PrivateKeySize })
        {
            // The sender started with this public key, so it must be used here too.
            dhsPub = existingPublicKey;
            dhsPriv = existingPrivateKey;
        }
        else
        {
            (dhsPub, dhsPriv) = GenerateDHKeyPair();
        }

        var state = new DoubleRatchetState
        {
            DHSPublic = Convert.ToBase64String(dhsPub),
            DHSPrivate = Convert.ToBase64String(dhsPriv),
            DHR = null,
            RK = Convert.ToBase64String(sharedSecret),
            CKs = null,
            CKr = null,
            Ns = 0,
            Nr = 0,
            PN = 0,
        };

        return (state, dhsPub);
    }

    public (DoubleRatchetState NewState, string EncodedMessage) Encrypt(
        DoubleRatchetState state, string plaintext)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(plaintext);

        if (state.CKs is null)
            throw new InvalidOperationException(
                "No sending chain key available. The session has not been initialized for sending.");

        var (nextCks, mk) = KdfChainKey(Convert.FromBase64String(state.CKs));

        var ad = BuildAssociatedData(state.DHSPublic, state.Ns, state.PN);

        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        var ciphertextBytes = new byte[plaintextBytes.Length];
        var tag = new byte[TagSize];

        using (var aes = new AesGcm(mk))
        {
            aes.Encrypt(nonce, plaintextBytes, ciphertextBytes, tag, ad);
        }

        var message = new RatchetMessage
        {
            DH = state.DHSPublic,
            N = state.Ns,
            PN = state.PN,
            Ciphertext = Convert.ToBase64String(ciphertextBytes),
            Nonce = Convert.ToBase64String(nonce),
            Tag = Convert.ToBase64String(tag),
        };

        var encoded = SerializeMessage(message);

        var newState = CloneState(state);
        newState.CKs = Convert.ToBase64String(nextCks);
        newState.Ns++;

        return (newState, encoded);
    }

    public (DoubleRatchetState NewState, string? Plaintext) Decrypt(
        DoubleRatchetState state, string encodedMessage)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(encodedMessage);

        RatchetMessage message;
        try
        {
            message = DeserializeMessage(encodedMessage);
        }
        catch (Exception ex)
        {
            throw new CryptographicException(
                "Failed to deserialize the ratchet message. The payload is malformed or not a valid RatchetMessage.", ex);
        }

        var skippedKey = BuildSkippedKey(message.DH, message.N);
        if (state.MKSkipped.TryGetValue(skippedKey, out var cachedMkBase64))
        {
            var cachedMk = Convert.FromBase64String(cachedMkBase64);
            var decryptedFromCache = TryDecryptWithKey(message, cachedMk);
            if (decryptedFromCache is null) return (state, null);

            var updatedState = CloneState(state);
            updatedState.MKSkipped.Remove(skippedKey);
            return (updatedState, decryptedFromCache);
        }

        var currentState = CloneState(state);

        if (state.DHR != message.DH)
        {
            try
            {
                currentState = SkipMessageKeys(currentState, message.PN);
            }
            catch (InvalidOperationException)
            {
                return (state, null);
            }

            currentState = DHRatchetStep(currentState, message.DH);
        }

        // Keeps the keys of missing messages.
        try
        {
            currentState = SkipMessageKeys(currentState, message.N);
        }
        catch (InvalidOperationException)
        {
            return (state, null);
        }

        if (currentState.CKr is null)
            throw new CryptographicException(
                "No receiving chain key is available after the DH ratchet step. " +
                "The session state is corrupt or the handshake was not completed.");

        var (nextCkr, mk) = KdfChainKey(Convert.FromBase64String(currentState.CKr));
        var plaintext = TryDecryptWithKey(message, mk);
        if (plaintext is null) return (state, null);

        currentState.CKr = Convert.ToBase64String(nextCkr);
        currentState.Nr++;

        return (currentState, plaintext);
    }

    // New root key and chain key (KDF_RK)
    private static (byte[] RootKey, byte[] ChainKey) KdfRootKey(byte[] rk, byte[] dhOut)
    {
        var derived = HKDF.DeriveKey(HashAlgorithmName.SHA256, dhOut, 64, rk, s_kdfRatchetInfo);
        return (derived[..32], derived[32..]);
    }

    // New chain key and message key (KDF_CK)
    private static (byte[] NextChainKey, byte[] MessageKey) KdfChainKey(byte[] ck)
    {
        var messageKey = HMACSHA256.HashData(ck, s_messageKeyInput);
        var nextChainKey = HMACSHA256.HashData(ck, s_chainKeyInput);
        return (nextChainKey, messageKey);
    }

    // Called when the other side uses a new public key. Renews the root key, both chain keys and the own key pair.
    private DoubleRatchetState DHRatchetStep(DoubleRatchetState state, string newRemoteDHBase64)
    {
        var theirNewDHPub = Convert.FromBase64String(newRemoteDHBase64);
        var ourPriv = Convert.FromBase64String(state.DHSPrivate);
        var ourPub = Convert.FromBase64String(state.DHSPublic);

        // New receiving chain
        var dhOutReceive = ComputeDH(ourPriv, ourPub, theirNewDHPub);
        var (rk1, ckr) = KdfRootKey(Convert.FromBase64String(state.RK), dhOutReceive);

        var (newDHsPub, newDHsPriv) = GenerateDHKeyPair();

        // New sending chain
        var dhOutSend = ComputeDH(newDHsPriv, newDHsPub, theirNewDHPub);
        var (rk2, cks) = KdfRootKey(rk1, dhOutSend);

        state.DHR = newRemoteDHBase64;
        state.PN = state.Ns;
        state.Ns = 0;
        state.Nr = 0;
        state.DHSPublic = Convert.ToBase64String(newDHsPub);
        state.DHSPrivate = Convert.ToBase64String(newDHsPriv);
        state.RK = Convert.ToBase64String(rk2);
        state.CKs = Convert.ToBase64String(cks);
        state.CKr = Convert.ToBase64String(ckr);

        return state;
    }

    // Stores the keys of skipped messages, because messages can arrive in the wrong order.
    private static DoubleRatchetState SkipMessageKeys(DoubleRatchetState state, int until)
    {
        if (state.Nr + DoubleRatchetState.MaxSkip < until)
            throw new InvalidOperationException(
                $"Too many skipped messages: {until - state.Nr} exceeds the maximum of {DoubleRatchetState.MaxSkip}.");

        if (state.CKr is null || state.Nr >= until)
            return state;

        while (state.Nr < until)
        {
            var (nextCk, mk) = KdfChainKey(Convert.FromBase64String(state.CKr));
            var key = BuildSkippedKey(state.DHR ?? string.Empty, state.Nr);
            state.MKSkipped[key] = Convert.ToBase64String(mk);
            state.CKr = Convert.ToBase64String(nextCk);
            state.Nr++;
        }

        return state;
    }

    private static byte[] BuildAssociatedData(string dhPublicBase64, int n, int pn)
    {
        var dhBytes = Convert.FromBase64String(dhPublicBase64);
        var buffer = new byte[dhBytes.Length + 8];
        dhBytes.CopyTo(buffer, 0);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(dhBytes.Length), n);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(dhBytes.Length + 4), pn);
        return buffer;
    }

    private static string? TryDecryptWithKey(RatchetMessage message, byte[] mk)
    {
        try
        {
            var nonce = Convert.FromBase64String(message.Nonce);
            var ciphertext = Convert.FromBase64String(message.Ciphertext);
            var tag = Convert.FromBase64String(message.Tag);
            var ad = BuildAssociatedData(message.DH, message.N, message.PN);
            var plaintextBytes = new byte[ciphertext.Length];

            using var aes = new AesGcm(mk);
            aes.Decrypt(nonce, ciphertext, tag, plaintextBytes, ad);
            return Encoding.UTF8.GetString(plaintextBytes);
        }
        catch
        {
            return null;
        }
    }

    private static string SerializeMessage(RatchetMessage message)
    {
        var json = JsonSerializer.Serialize(message, s_jsonOptions);
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
    }

    private static RatchetMessage DeserializeMessage(string encoded)
    {
        var json = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
        return JsonSerializer.Deserialize<RatchetMessage>(json, s_jsonOptions)
            ?? throw new InvalidOperationException("Deserialized RatchetMessage was null.");
    }

    private static (byte[] PublicKey, byte[] PrivateKey) ExportRawKeyPair(ECDiffieHellman ecdh)
    {
        var p = ecdh.ExportParameters(includePrivateParameters: true);
        var pub = new byte[PublicKeySize];
        var priv = new byte[PrivateKeySize];
        p.Q.X!.CopyTo(pub, 0);
        p.Q.Y!.CopyTo(pub, 32);
        p.D!.CopyTo(priv, 0);
        return (pub, priv);
    }

    private static ECDiffieHellman ImportRawKeyPair(byte[] privateKey, byte[] publicKey)
    {
        return ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = publicKey[..32], Y = publicKey[32..64] },
            D = privateKey,
        });
    }

    private static ECDiffieHellman ImportRawPublicKey(byte[] publicKey)
    {
        if (publicKey.Length != PublicKeySize)
            throw new CryptographicException(
                $"Public key must be {PublicKeySize} bytes (P-256 X||Y). Got {publicKey.Length} bytes.");

        // Importing the key this way also works on Windows.
        var spki = new byte[s_p256SpkiPrefix.Length + PublicKeySize];
        s_p256SpkiPrefix.CopyTo(spki, 0);
        publicKey.CopyTo(spki, s_p256SpkiPrefix.Length);

        var ecdh = ECDiffieHellman.Create();
        ecdh.ImportSubjectPublicKeyInfo(spki, out _);
        return ecdh;
    }

    private static string BuildSkippedKey(string dhr, int n) => $"{dhr}:{n}";

    private static DoubleRatchetState CloneState(DoubleRatchetState s) => new()
    {
        DHSPublic = s.DHSPublic,
        DHSPrivate = s.DHSPrivate,
        DHR = s.DHR,
        RK = s.RK,
        CKs = s.CKs,
        CKr = s.CKr,
        Ns = s.Ns,
        Nr = s.Nr,
        PN = s.PN,
        MKSkipped = new Dictionary<string, string>(s.MKSkipped),
    };
}
