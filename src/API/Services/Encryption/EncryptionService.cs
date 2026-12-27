using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using API.Data.Encryption;
using API.Data.Encryption.DTOs;
using API.Services.Encryption.DoubleRatchet;
using libsignal;
using libsignal.ecc;
using libsignal.protocol;
using Microsoft.EntityFrameworkCore;
using Strilanc.Value;

namespace API.Services.Encryption;

// End-to-end encryption with the Signal protocol. The sessions are stored in SessionEntity.SessionRecord as JSON.
// Plain Base64 is never sent and never accepted.
public sealed class EncryptionService : IEncryptionService
{
    // First message of a session, old format
    public const int MessageTypePreKey = 1;

    // Message of an existing session
    public const int MessageTypeNormal = 2;

    // First message of a session, Signal format
    public const int MessageTypePreKeyWhisper = 3;

    private readonly ApplicationDbContext _dbContext;
    private readonly ISessionService _sessionService;
    private readonly IDeviceService _deviceService;
    private readonly IDoubleRatchetService _doubleRatchet;
    private readonly ILogger<EncryptionService> _logger;
    private readonly SessionLockManager _sessionLockManager;

    // Same limit as in libsignal
    private const int MaxSkippedMessages = 2000;

    private static readonly JsonSerializerOptions s_jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    public EncryptionService(
        ApplicationDbContext dbContext,
        ISessionService sessionService,
        IDeviceService deviceService,
        IDoubleRatchetService doubleRatchet,
        ILogger<EncryptionService> logger,
        SessionLockManager sessionLockManager)
    {
        _dbContext = dbContext;
        _sessionService = sessionService;
        _deviceService = deviceService;
        _doubleRatchet = doubleRatchet;
        _logger = logger;
        _sessionLockManager = sessionLockManager;
    }

    public int GetServerDeviceId()
    {
        // Only a short read at the start and for health checks.
        var cfg = _dbContext.ServerConfigs.AsNoTracking().FirstOrDefault();
        return cfg?.ServerDeviceId ?? 0;
    }

    public async Task<bool> HasActiveSessionAsync(
        Guid userId,
        int deviceId,
        CancellationToken cancellationToken = default)
    {
        var serverDevice = await GetServerDeviceEntityAsync(cancellationToken);
        if (serverDevice is null) return false;

        var session = await _sessionService.GetSessionAsync(
            serverDevice.Id, userId, deviceId, cancellationToken);

        return session is not null;
    }

    public async Task<string?> DecryptAsync(
        EncryptedEnvelope envelope,
        Guid? deviceOwnerId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        _logger.LogDebug(
            "DecryptAsync: senderId={SenderId} senderDeviceId={SenderDeviceId} messageType={MessageType}",
            envelope.SenderId, envelope.SenderDeviceId, envelope.MessageType);

        var serverDevice = await GetServerDeviceEntityAsync(cancellationToken);
        if (serverDevice is null)
        {
            _logger.LogError("DecryptAsync failed: server device not found in database");
            return null;
        }

        byte[] cipherBytes;
        try
        {
            cipherBytes = Convert.FromBase64String(envelope.Ciphertext);
        }
        catch (FormatException ex)
        {
            _logger.LogWarning(ex,
                "DecryptAsync failed: ciphertext is not valid Base64 (senderId={SenderId})",
                envelope.SenderId);
            return null;
        }

        // The lock covers the whole process, so that two requests can't change the session at the same time.
        var lockKey = $"{serverDevice.Id}:{envelope.SenderId}:{envelope.SenderDeviceId}";
        using var _lock = await _sessionLockManager.AcquireAsync(lockKey, cancellationToken);

        var existingSession = await _sessionService.GetSessionAsync(
            serverDevice.Id, envelope.SenderId, envelope.SenderDeviceId, cancellationToken);

        var isDraSession = existingSession is not null
    && (TryParseDoubleRatchetState(existingSession.SessionRecord, out _)
        || SignalDraState.TryParse(existingSession.SessionRecord, out _));

        var context = new EncryptionContext
        {
            Operation = "decrypt",
            HasSession = existingSession is not null,
            HasPreKeyBundle = false,
            HasServerDevice = true,
            IsDraSession = isDraSession,
            IsBase64Payload = false,
            MessageType = envelope.MessageType,
        };

        try
        {
            ValidateEncryptionState(context);
        }
        catch (EncryptionValidationException ex)
        {
            _logger.LogWarning(ex,
                "DecryptAsync validation failed (senderId={SenderId}, messageType={MessageType}): {Reason}",
                envelope.SenderId, envelope.MessageType, ex.Message);
            return null;
        }

        // The lock is held until the session is saved.
        return envelope.MessageType switch
        {
            MessageTypePreKey => await DecryptPreKeyMessageAsync(
                serverDevice, envelope, cipherBytes, deviceOwnerId, cancellationToken),

            MessageTypePreKeyWhisper => await DecryptPreKeyMessageAsync(
                serverDevice, envelope, cipherBytes, deviceOwnerId, cancellationToken),

            MessageTypeNormal => await DecryptNormalMessageAsync(
                serverDevice, existingSession!, envelope, deviceOwnerId, cancellationToken),

            _ => null,
        };
    }

    public async Task<EncryptedResponse> EncryptAsync(
        Guid recipientUserId,
        int recipientDeviceId,
        string plaintext,
        Guid? deviceOwnerId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plaintext);

        _logger.LogDebug(
            "EncryptAsync: recipientUserId={RecipientUserId} recipientDeviceId={RecipientDeviceId}",
            recipientUserId, recipientDeviceId);

        var serverDevice = await GetServerDeviceEntityAsync(cancellationToken);
        if (serverDevice is null)
        {
            _logger.LogError("EncryptAsync failed: server device not found in database");
            return ErrorResponse("Server E2EE device not initialized.", serverDeviceId: 0);
        }

        // The lock covers the whole process, so that two requests can't change the session at the same time.
        var lockKey = $"{serverDevice.Id}:{recipientUserId}:{recipientDeviceId}";
        using var _lock = await _sessionLockManager.AcquireAsync(lockKey, cancellationToken);

        var existingSession = await _sessionService.GetSessionAsync(
            serverDevice.Id, recipientUserId, recipientDeviceId, cancellationToken);

        if (existingSession is not null
            && await IsSessionUsableAsync(existingSession, recipientDeviceId, deviceOwnerId, cancellationToken))
        {
            return await EncryptNormalMessageAsync(
                serverDevice, existingSession, recipientUserId, recipientDeviceId,
                plaintext, cancellationToken);
        }

        var preKeyBundle = await _deviceService.GetPreKeyBundleAsync(
            deviceOwnerId ?? recipientUserId, recipientDeviceId, cancellationToken);
        if (preKeyBundle is null)
        {
            _logger.LogWarning(
                "EncryptAsync: no keys for device {RecipientDeviceId}, response is not sent",
                recipientDeviceId);
            return ErrorResponse("No keys registered for this device.", serverDevice.DeviceId);
        }

        if (HasSignalKeys(preKeyBundle))
        {
            return await EncryptSignalPreKeyMessageAsync(
                serverDevice, recipientUserId, recipientDeviceId,
                preKeyBundle, plaintext, cancellationToken);
        }

        return await EncryptPreKeyMessageAsync(
            serverDevice, recipientUserId, recipientDeviceId,
            preKeyBundle, plaintext, cancellationToken);
    }

    // Checks if a response to this device can be encrypted.
    public async Task<bool> CanEncryptAsync(
        Guid recipientUserId,
        int recipientDeviceId,
        Guid? deviceOwnerId = null,
        CancellationToken cancellationToken = default)
    {
        var serverDevice = await GetServerDeviceEntityAsync(cancellationToken);
        if (serverDevice is null) return false;

        var session = await _sessionService.GetSessionAsync(
            serverDevice.Id, recipientUserId, recipientDeviceId, cancellationToken);
        if (session is not null
            && await IsSessionUsableAsync(session, recipientDeviceId, deviceOwnerId, cancellationToken))
        {
            return true;
        }

        var ownerId = deviceOwnerId ?? recipientUserId;
        return await _dbContext.Devices.AsNoTracking().AnyAsync(
            d => d.UserId == ownerId && d.DeviceId == recipientDeviceId && d.IsActive, cancellationToken);
    }

    // A session can no longer be used after the device registered new keys.
    private async Task<bool> IsSessionUsableAsync(
        SessionEntity session, int deviceId, Guid? deviceOwnerId, CancellationToken cancellationToken)
    {
        if (!SignalDraState.TryParse(session.SessionRecord, out var signalState) || signalState is null)
            return TryParseDoubleRatchetState(session.SessionRecord, out _);

        if (deviceOwnerId is null) return true;

        var identityKey = await GetDeviceIdentityKeyAsync(deviceId, deviceOwnerId.Value, cancellationToken);
        return identityKey is null || IsSameKey(identityKey, signalState.IKRemotePublic);
    }

    // Checks if a message is from the registered device of the logged-in user.
    private async Task<bool> IsSentByDeviceOwnerAsync(
        string? senderIdentityKey, int deviceId, Guid? deviceOwnerId, CancellationToken cancellationToken)
    {
        if (deviceOwnerId is null) return true;

        var identityKey = await GetDeviceIdentityKeyAsync(deviceId, deviceOwnerId.Value, cancellationToken);
        return identityKey is not null && IsSameKey(identityKey, senderIdentityKey);
    }

    private Task<string?> GetDeviceIdentityKeyAsync(int deviceId, Guid ownerId, CancellationToken cancellationToken) =>
        _dbContext.Devices.AsNoTracking()
            .Where(d => d.UserId == ownerId && d.DeviceId == deviceId && d.IsActive)
            .Select(d => (string?)d.IdentityPublicKey)
            .FirstOrDefaultAsync(cancellationToken);

    // Checks if a Signal message was changed after the sender encrypted it. The last bytes of the message are a
    // checksum that only the sender and the server can create.
    private static bool HasValidMac(byte[] message, byte[] macKey, byte[] senderIdentityKey, byte[] receiverIdentityKey)
    {
        if (message.Length <= SignalWireFormat.MacSize) return false;

        byte[] content = [.. senderIdentityKey, .. receiverIdentityKey, .. message[..^SignalWireFormat.MacSize]];
        var expected = HMACSHA256.HashData(macKey, content);
        return CryptographicOperations.FixedTimeEquals(
            expected.AsSpan(0, SignalWireFormat.MacSize), message.AsSpan(message.Length - SignalWireFormat.MacSize));
    }

    private static bool IsSameKey(string first, string? second)
    {
        if (string.IsNullOrEmpty(second)) return false;
        try
        {
            return NormalisePublicKey(Convert.FromBase64String(first))
                .SequenceEqual(NormalisePublicKey(Convert.FromBase64String(second)));
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return false;
        }
    }

    private static bool HasSignalKeys(PreKeyBundleResponse bundle)
    {
        try { return IsCurve25519Key(NormalisePublicKey(Convert.FromBase64String(bundle.SignedPreKeyPublic))); }
        catch (Exception ex) when (ex is FormatException or CryptographicException) { return false; }
    }

    // Type 1 is our old JSON format, type 3 is the Signal format. If the Signal format can't be read, JSON is tried.
    private async Task<string?> DecryptPreKeyMessageAsync(
        DeviceEntity serverDevice,
        EncryptedEnvelope envelope,
        byte[] cipherBytes,
        Guid? deviceOwnerId,
        CancellationToken cancellationToken)
    {
        PreKeyRatchetMessage? preKeyMsg = null;
        SignalWireFormat.PreKeyWhisperMessage? signalParsed = null;
        byte[]? signalBaseKeyRaw = null;
        byte[]? signalInnerCipher = null;
        bool isSignalWireFormat = false;

        if (envelope.MessageType == MessageTypePreKeyWhisper &&
            SignalWireFormat.TryParsePreKeyWhisperMessage(cipherBytes, out signalParsed) &&
            signalParsed?.BaseKey != null && signalParsed.InnerMessage?.RatchetKey != null)
        {
            _logger.LogDebug(
                "DecryptPreKeyMessageAsync: parsed Signal PreKeyWhisperMessage (senderId={SenderId}, signedPreKeyId={SpkId}, preKeyId={PkId})",
                envelope.SenderId, signalParsed.SignedPreKeyId, signalParsed.PreKeyId);
            signalBaseKeyRaw = signalParsed.BaseKey;
            signalInnerCipher = signalParsed.InnerMessage.Ciphertext;
            isSignalWireFormat = true;
        }
        else
        {
            try
            {
                var json = Encoding.UTF8.GetString(cipherBytes);
                preKeyMsg = JsonSerializer.Deserialize<PreKeyRatchetMessage>(json, s_jsonOptions)
                    ?? throw new InvalidOperationException("Deserialized PreKeyRatchetMessage is null.");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "DecryptPreKeyMessageAsync: cannot parse in Signal wire-format or JSON " +
                    "(senderId={SenderId}, messageType={MessageType}, bytes={Len})",
                    envelope.SenderId, envelope.MessageType, cipherBytes.Length);
                return null;
            }
        }

        var (spkPublicB64, spkPrivateB64) = await _deviceService.GetSignedPreKeyAsync(
            serverDevice.Id, cancellationToken);

        if (spkPrivateB64 is null || spkPublicB64 is null)
        {
            _logger.LogError(
                "DecryptPreKeyMessageAsync: server device {DeviceEntityId} has no signed pre-key private key",
                serverDevice.Id);
            return null;
        }

        byte[] spkPrivateRaw;
        byte[] spkPublicNorm;
        try
        {
            spkPrivateRaw = Convert.FromBase64String(spkPrivateB64);
            spkPublicNorm = NormalisePublicKey(Convert.FromBase64String(spkPublicB64));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "DecryptPreKeyMessageAsync: could not decode signed pre-key for device {DeviceEntityId}",
                serverDevice.Id);
            return null;
        }

        bool isSignalCurve25519 = IsCurve25519Key(spkPublicNorm);

        if (isSignalWireFormat && isSignalCurve25519 && signalParsed is not null)
        {
            return await DecryptSignalX3DHMessageAsync(
                serverDevice, envelope, signalParsed,
                spkPublicNorm, spkPrivateRaw, deviceOwnerId, cancellationToken);
        }

        // Old JSON format with P-256
        byte[] senderBaseKey;
        if (isSignalWireFormat && signalBaseKeyRaw != null)
        {
            try { senderBaseKey = NormalisePublicKey(signalBaseKeyRaw); }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "DecryptPreKeyMessageAsync: cannot normalise Signal base key (senderId={SenderId})",
                    envelope.SenderId);
                return null;
            }
        }
        else if (preKeyMsg != null)
        {
            try { senderBaseKey = NormalisePublicKey(Convert.FromBase64String(preKeyMsg.BaseKey)); }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "DecryptPreKeyMessageAsync: cannot decode sender base key (senderId={SenderId})",
                    envelope.SenderId);
                return null;
            }
        }
        else
        {
            _logger.LogWarning("DecryptPreKeyMessageAsync: no valid base key (senderId={SenderId})", envelope.SenderId);
            return null;
        }

        byte[] spkPrivate;
        try { spkPrivate = NormalisePrivateKey(spkPrivateRaw); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DecryptPreKeyMessageAsync: cannot normalise SPK private key");
            return null;
        }

        byte[] sharedSecret;
        try { sharedSecret = _doubleRatchet.ComputeDH(spkPrivate, spkPublicNorm, senderBaseKey); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DecryptPreKeyMessageAsync: ECDH failed (senderId={SenderId})", envelope.SenderId);
            return null;
        }

        DoubleRatchetState draState;
        try { (draState, _) = _doubleRatchet.InitializeReceiver(sharedSecret, spkPublicNorm, spkPrivate); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DecryptPreKeyMessageAsync: DRA receiver init failed (senderId={SenderId})", envelope.SenderId);
            return null;
        }

        string? plaintext;
        DoubleRatchetState newState;
        try
        {
            var innerCiphertextArg = isSignalWireFormat && signalInnerCipher != null
                ? Convert.ToBase64String(signalInnerCipher)
                : preKeyMsg?.Message is { } im ? SerializeRatchetMessageAsBase64(im) : envelope.Ciphertext;
            (newState, plaintext) = _doubleRatchet.Decrypt(draState, innerCiphertextArg);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "DecryptPreKeyMessageAsync: DRA decrypt failed (senderId={SenderId})", envelope.SenderId);
            return null;
        }

        if (plaintext is null)
        {
            _logger.LogWarning("DecryptPreKeyMessageAsync: DRA returned null plaintext (senderId={SenderId})", envelope.SenderId);
            return null;
        }

        var sessionRecord = SerializeState(newState);
        await _sessionService.StoreSessionAsync(
            serverDevice.Id, envelope.SenderId, envelope.SenderDeviceId,
            sessionRecord, cancellationToken);

        _logger.LogInformation(
            "DecryptPreKeyMessageAsync: PreKey session established (senderId={SenderId})",
            envelope.SenderId);

        return plaintext;
    }

    // Opens the first message of a session (type 3), see https://signal.org/docs/specifications/x3dh/
    // 1. Calculate the shared secret from the keys of both sides.
    // 2. Calculate the keys of the message from it.
    // 3. Check the MAC, then decrypt with AES-256-CBC.
    private async Task<string?> DecryptSignalX3DHMessageAsync(
        DeviceEntity serverDevice,
        EncryptedEnvelope envelope,
        SignalWireFormat.PreKeyWhisperMessage parsed,
        byte[] spkPublicNorm,
        byte[] spkPrivateRaw,
        Guid? deviceOwnerId,
        CancellationToken cancellationToken)
    {
        var (ikPublicB64, ikPrivateB64) = await _deviceService.GetIdentityKeyAsync(serverDevice.Id, cancellationToken);
        if (ikPrivateB64 is null)
        {
            _logger.LogError("DecryptSignalX3DH: no identity private key for server device {Id}", serverDevice.Id);
            return null;
        }

        byte[] ikPrivateRaw;
        byte[] ikPublicNorm;
        try
        {
            ikPrivateRaw = Convert.FromBase64String(ikPrivateB64);
            ikPublicNorm = NormalisePublicKey(Convert.FromBase64String(ikPublicB64!));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DecryptSignalX3DH: cannot decode identity key");
            return null;
        }

        byte[] senderBaseKeyNorm;     // EKa in the specification
        byte[] senderIdentityNorm;    // IKa in the specification
        byte[] ratchetKeyNorm;        // First ratchet key of the sender

        try
        {
            senderBaseKeyNorm   = NormalisePublicKey(parsed.BaseKey!);
            senderIdentityNorm  = parsed.IdentityKey != null
                ? NormalisePublicKey(parsed.IdentityKey)
                : senderBaseKeyNorm;   // Used if there is no identity key
            ratchetKeyNorm      = NormalisePublicKey(parsed.InnerMessage!.RatchetKey!);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "DecryptSignalX3DH: cannot decode sender keys (senderId={SenderId})", envelope.SenderId);
            return null;
        }

        if (!await IsSentByDeviceOwnerAsync(
                Convert.ToBase64String(senderIdentityNorm), envelope.SenderDeviceId, deviceOwnerId, cancellationToken))
        {
            _logger.LogWarning(
                "DecryptSignalX3DH: identity key does not belong to a registered device of the user (senderDeviceId={SenderDeviceId})",
                envelope.SenderDeviceId);
            return null;
        }

        _logger.LogDebug(
            "DecryptSignalX3DH keys — ikPriv={IkPrivLen}B ikPub={IkPubLen}B spkPriv={SpkPrivLen}B " +
            "senderBaseKey={BaseKeyLen}B senderIdentity={IdentKeyLen}B ratchetKey={RatchetKeyLen}B preKeyId={PreKeyId}",
            ikPrivateRaw.Length, ikPublicNorm.Length, spkPrivateRaw.Length,
            senderBaseKeyNorm.Length, senderIdentityNorm.Length, ratchetKeyNorm.Length,
            parsed.PreKeyId);

        byte[] masterSecret;
        try
        {
            // DH1 to DH4 as in the specification. DH1: signed key of the server, identity key of the sender.
            var dh1 = Curve.calculateAgreement(
                Curve.decodePoint(senderIdentityNorm, 0),
                Curve.decodePrivatePoint(spkPrivateRaw));

            // DH2: identity key of the server, session key of the sender.
            var dh2 = Curve.calculateAgreement(
                Curve.decodePoint(senderBaseKeyNorm, 0),
                Curve.decodePrivatePoint(ikPrivateRaw));

            // DH3: signed key of the server, session key of the sender.
            var dh3 = Curve.calculateAgreement(
                Curve.decodePoint(senderBaseKeyNorm, 0),
                Curve.decodePrivatePoint(spkPrivateRaw));

            // 32 bytes of 0xFF, then DH1 to DH3 and maybe DH4
            var f = new byte[32];
            Array.Fill(f, (byte)0xFF);
            masterSecret = [.. f, .. dh1, .. dh2, .. dh3];

            // DH4: one-time key of the server, session key of the sender.
            if (parsed.PreKeyId != 0)
            {
                var opkPrivB64 = await _deviceService.GetPreKeyPrivateKeyAsync(
                    serverDevice.Id, parsed.PreKeyId, cancellationToken);
                if (opkPrivB64 != null)
                {
                    var dh4 = Curve.calculateAgreement(
                        Curve.decodePoint(senderBaseKeyNorm, 0),
                        Curve.decodePrivatePoint(Convert.FromBase64String(opkPrivB64)));
                    masterSecret = [.. masterSecret, .. dh4];
                }
                else
                {
                    _logger.LogWarning(
                        "DecryptSignalX3DH: one-time prekey {PreKeyId} not found or has no private key " +
                        "(senderId={SenderId}). Proceeding without DH4.",
                        parsed.PreKeyId, envelope.SenderId);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DecryptSignalX3DH: X3DH ECDH failed (senderId={SenderId})", envelope.SenderId);
            return null;
        }

        byte[] rootKey;
        byte[] chainKey;
        try
        {
            var derived = HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                ikm: masterSecret,
                outputLength: 64,
                salt: new byte[32],
                info: Encoding.UTF8.GetBytes("WhisperText"));
            rootKey  = derived[..32];
            chainKey = derived[32..];
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DecryptSignalX3DH: HKDF WhisperText failed (senderId={SenderId})", envelope.SenderId);
            return null;
        }

        // New root key and receiving chain
        byte[] receivingChainKey;
        try
        {
            var dhRatchet = Curve.calculateAgreement(
                Curve.decodePoint(ratchetKeyNorm, 0),
                Curve.decodePrivatePoint(spkPrivateRaw));

            var ratchetDerived = HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                ikm: dhRatchet,
                outputLength: 64,
                salt: rootKey,
                info: Encoding.UTF8.GetBytes("WhisperRatchet"));
            rootKey = ratchetDerived[..32];
            receivingChainKey = ratchetDerived[32..];
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DecryptSignalX3DH: DH ratchet step failed (senderId={SenderId})", envelope.SenderId);
            return null;
        }

        byte[] messageKey = HMACSHA256.HashData(receivingChainKey, new byte[] { 0x01 });

        byte[] cipherKey;
        byte[] macKey;
        byte[] iv;
        try
        {
            var mkExpanded = HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                ikm: messageKey,
                outputLength: 80,
                salt: new byte[32],
                info: Encoding.UTF8.GetBytes("WhisperMessageKeys"));
            cipherKey = mkExpanded[..32];
            macKey    = mkExpanded[32..64];
            iv        = mkExpanded[64..80];
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DecryptSignalX3DH: message key expansion failed (senderId={SenderId})", envelope.SenderId);
            return null;
        }

        string? plaintext;
        try
        {
            if (!HasValidMac(parsed.MessageBytes!, macKey, senderIdentityNorm, ikPublicNorm))
                throw new CryptographicException("The message was changed or the keys do not match.");

            var ciphertextBytes = parsed.InnerMessage!.Ciphertext!;
            using var aes = Aes.Create();
            aes.Key  = cipherKey;
            aes.IV   = iv;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            using var decryptor = aes.CreateDecryptor();
            var plaintextBytes = decryptor.TransformFinalBlock(ciphertextBytes, 0, ciphertextBytes.Length);
            plaintext = Encoding.UTF8.GetString(plaintextBytes);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "DecryptSignalX3DH: decrypt failed (senderId={SenderId}). " +
                "Possible key mismatch or message corruption.", envelope.SenderId);

            // Without the old session, the client has to start a new one.
            var staleSession = await _sessionService.GetSessionAsync(
                serverDevice.Id, envelope.SenderId, envelope.SenderDeviceId, cancellationToken);
            if (staleSession is not null)
            {
                await _sessionService.DeleteSessionAsync(staleSession.Id, cancellationToken);
                _logger.LogInformation(
                    "DecryptSignalX3DH: deleted stale session for senderId={SenderId} to force re-handshake.",
                    envelope.SenderId);
            }
            return null;
        }

        // The sending chain is created with the first response.
        var nextCkr = HMACSHA256.HashData(receivingChainKey, new byte[] { 0x02 });
        var signalState = new SignalDraState
        {
            DHSPublic     = Convert.ToBase64String(spkPublicNorm),
            DHSPrivate    = Convert.ToBase64String(spkPrivateRaw),
            DHR           = Convert.ToBase64String(ratchetKeyNorm),
            RK            = Convert.ToBase64String(rootKey),
            CKr           = Convert.ToBase64String(nextCkr),
            Nr            = 1,
            Cks           = null,   // Created with the first response
            Ns            = 0,
            IKLocalPublic  = Convert.ToBase64String(ikPublicNorm),
            IKRemotePublic = Convert.ToBase64String(senderIdentityNorm),
        };
        var sessionRecord = SerializeSignalState(signalState);
        await _sessionService.StoreSessionAsync(
            serverDevice.Id, envelope.SenderId, envelope.SenderDeviceId,
            sessionRecord, cancellationToken);

        _logger.LogInformation(
            "DecryptSignalX3DH: Signal session established (senderId={SenderId}, senderDeviceId={SenderDeviceId})",
            envelope.SenderId, envelope.SenderDeviceId);

        return plaintext;
    }

    private async Task<string?> DecryptNormalMessageAsync(
        DeviceEntity serverDevice,
        SessionEntity session,
        EncryptedEnvelope envelope,
        Guid? deviceOwnerId,
        CancellationToken cancellationToken)
    {
        // Signal sessions first, then the old format
        if (SignalDraState.TryParse(session.SessionRecord, out var signalState) && signalState is not null)
        {
            if (!await IsSentByDeviceOwnerAsync(
                    signalState.IKRemotePublic, envelope.SenderDeviceId, deviceOwnerId, cancellationToken))
            {
                _logger.LogWarning(
                    "DecryptNormalMessageAsync: session does not belong to a registered device of the user (senderDeviceId={SenderDeviceId})",
                    envelope.SenderDeviceId);
                return null;
            }

            byte[] cipherBytes;
            try { cipherBytes = Convert.FromBase64String(envelope.Ciphertext); }
            catch { return null; }
            return await DecryptSignalNormalMessageAsync(
                serverDevice, signalState, envelope, cipherBytes, cancellationToken);
        }

        if (!TryParseDoubleRatchetState(session.SessionRecord, out var draState))
        {
            _logger.LogWarning(
                "DecryptNormalMessageAsync: unreadable session for senderId={SenderId}",
                envelope.SenderId);
            return null;
        }

        string? plaintext;
        DoubleRatchetState newState;
        try
        {
            (newState, plaintext) = _doubleRatchet.Decrypt(draState!, envelope.Ciphertext);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "DecryptNormalMessageAsync: DRA decrypt threw (senderId={SenderId})",
                envelope.SenderId);
            return null;
        }

        if (plaintext is null)
        {
            _logger.LogWarning(
                "DecryptNormalMessageAsync: DRA returned null plaintext (senderId={SenderId})",
                envelope.SenderId);

            var ctx = new EncryptionContext
            {
                Operation = "decrypt",
                HasSession = true,
                HasPreKeyBundle = false,
                HasServerDevice = true,
                IsDraSession = true,
                IsBase64Payload = false,
                ChainKeyRotationAttempted = true,
                ChainKeyRotationSucceeded = false,
                MessageType = MessageTypeNormal,
            };
            try { ValidateEncryptionState(ctx); }
            catch (EncryptionValidationException ex)
            {
                _logger.LogWarning(ex,
                    "DecryptNormalMessageAsync: chain-key rotation failure (senderId={SenderId}): {Reason}",
                    envelope.SenderId, ex.Message);
            }

            return null;
        }

        var sessionRecord = SerializeState(newState);
        await _sessionService.StoreSessionAsync(
            serverDevice.Id, envelope.SenderId, envelope.SenderDeviceId,
            sessionRecord, cancellationToken);

        return plaintext;
    }

    // Starts a session with a device that has P-256 keys (type 1).
    private async Task<EncryptedResponse> EncryptPreKeyMessageAsync(
        DeviceEntity serverDevice,
        Guid recipientUserId,
        int recipientDeviceId,
        PreKeyBundleResponse preKeyBundle,
        string plaintext,
        CancellationToken cancellationToken)
    {
        byte[] recipientSpkPublic;
        try
        {
            var raw = Convert.FromBase64String(preKeyBundle.SignedPreKeyPublic);
            recipientSpkPublic = NormalisePublicKey(raw);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "EncryptPreKeyMessageAsync: cannot decode recipient signed pre-key (recipientUserId={RecipientUserId})",
                recipientUserId);
            return ErrorResponse("Invalid recipient pre-key bundle.", serverDevice.DeviceId);
        }

        var (ephemeralPub, ephemeralPriv) = _doubleRatchet.GenerateDHKeyPair();

        byte[] sharedSecret;
        try
        {
            sharedSecret = _doubleRatchet.ComputeDH(ephemeralPriv, ephemeralPub, recipientSpkPublic);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "EncryptPreKeyMessageAsync: ECDH failed (recipientUserId={RecipientUserId})",
                recipientUserId);
            return ErrorResponse("ECDH key agreement failed.", serverDevice.DeviceId);
        }

        DoubleRatchetState draState;
        try
        {
            draState = _doubleRatchet.InitializeSender(sharedSecret, recipientSpkPublic);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "EncryptPreKeyMessageAsync: DRA sender init failed (recipientUserId={RecipientUserId})",
                recipientUserId);
            return ErrorResponse("DRA session initialization failed.", serverDevice.DeviceId);
        }

        DoubleRatchetState newState;
        string encodedMessage;
        try
        {
            (newState, encodedMessage) = _doubleRatchet.Encrypt(draState, plaintext);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "EncryptPreKeyMessageAsync: DRA encrypt failed (recipientUserId={RecipientUserId})",
                recipientUserId);
            return ErrorResponse("DRA encryption failed.", serverDevice.DeviceId);
        }

        RatchetMessage innerMsg;
        try
        {
            var innerJson = Encoding.UTF8.GetString(Convert.FromBase64String(encodedMessage));
            innerMsg = JsonSerializer.Deserialize<RatchetMessage>(innerJson, s_jsonOptions)!;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "EncryptPreKeyMessageAsync: cannot deserialise encoded ratchet message");
            return ErrorResponse("DRA message serialization failed.", serverDevice.DeviceId);
        }

        var preKeyRatchetMsg = new PreKeyRatchetMessage
        {
            BaseKey = Convert.ToBase64String(ephemeralPub),
            Message = innerMsg,
        };

        var outerJson = JsonSerializer.Serialize(preKeyRatchetMsg, s_jsonOptions);
        var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(outerJson));

        var sessionRecord = SerializeState(newState);
        await _sessionService.StoreSessionAsync(
            serverDevice.Id, recipientUserId, recipientDeviceId,
            sessionRecord, cancellationToken);

        _logger.LogInformation(
            "EncryptPreKeyMessageAsync: PreKey session created for recipient {RecipientUserId}/{RecipientDeviceId}",
            recipientUserId, recipientDeviceId);

        return new EncryptedResponse
        {
            Success = true,
            Payload = payload,
            MessageType = MessageTypePreKey,
            ServerDeviceId = serverDevice.DeviceId,
        };
    }

    // Message of an existing session with P-256 keys (type 2)
    private async Task<EncryptedResponse> EncryptNormalMessageAsync(
        DeviceEntity serverDevice,
        SessionEntity session,
        Guid recipientUserId,
        int recipientDeviceId,
        string plaintext,
        CancellationToken cancellationToken)
    {
        if (SignalDraState.TryParse(session.SessionRecord, out var signalState) && signalState is not null)
        {
            _logger.LogDebug("EncryptNormalMessageAsync: Signal DRA session detected for recipient {RecipientUserId}/{RecipientDeviceId}", recipientUserId, recipientDeviceId);

            return await EncryptSignalNormalMessageAsync(serverDevice, signalState, recipientUserId, recipientDeviceId, plaintext, cancellationToken);
        }

        if (!TryParseDoubleRatchetState(session.SessionRecord, out var draState))
        {
            return ErrorResponse("Unreadable session.", serverDevice.DeviceId);
        }

        DoubleRatchetState newState;
        string encodedMessage;
        try
        {
            (newState, encodedMessage) = _doubleRatchet.Encrypt(draState!, plaintext);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "EncryptNormalMessageAsync: DRA encrypt failed (recipientUserId={RecipientUserId})",
                recipientUserId);
            return ErrorResponse("DRA encryption failed.", serverDevice.DeviceId);
        }

        if (string.IsNullOrEmpty(encodedMessage))
        {
            var ctx = new EncryptionContext
            {
                Operation = "encrypt",
                HasSession = true,
                HasPreKeyBundle = false,
                HasServerDevice = true,
                IsDraSession = true,
                IsBase64Payload = false,
                ChainKeyRotationAttempted = true,
                ChainKeyRotationSucceeded = false,
                MessageType = MessageTypeNormal,
            };
            try { ValidateEncryptionState(ctx); }
            catch (EncryptionValidationException ex)
            {
                _logger.LogWarning(ex,
                    "EncryptNormalMessageAsync: chain-key rotation failure (recipientUserId={RecipientUserId})",
                    recipientUserId);
            }
            return ErrorResponse("Chain-key rotation failed.", serverDevice.DeviceId);
        }

        var sessionRecord = SerializeState(newState);
        await _sessionService.StoreSessionAsync(
            serverDevice.Id, recipientUserId, recipientDeviceId,
            sessionRecord, cancellationToken);

        return new EncryptedResponse
        {
            Success = true,
            Payload = encodedMessage,
            MessageType = MessageTypeNormal,
            ServerDeviceId = serverDevice.DeviceId,
        };
    }

    // Starts a Signal session with the registered keys of the device. This allows encrypted responses before the
    // device has sent anything. See https://signal.org/docs/specifications/x3dh/
    private async Task<EncryptedResponse> EncryptSignalPreKeyMessageAsync(
        DeviceEntity serverDevice,
        Guid recipientUserId,
        int recipientDeviceId,
        PreKeyBundleResponse bundle,
        string plaintext,
        CancellationToken cancellationToken)
    {
        SignalDraState state;
        try
        {
            var (identityPublic, identityPrivate) = await _deviceService.GetIdentityKeyAsync(serverDevice.Id, cancellationToken);
            if (identityPublic is null || identityPrivate is null)
            {
                _logger.LogError("EncryptSignalPreKeyMessageAsync: server device has no identity key");
                return ErrorResponse("Server identity key missing.", serverDevice.DeviceId);
            }

            var serverIdentityPublic = NormalisePublicKey(Convert.FromBase64String(identityPublic));
            var serverIdentityPrivate = Curve.decodePrivatePoint(Convert.FromBase64String(identityPrivate));
            var clientIdentityBytes = NormalisePublicKey(Convert.FromBase64String(bundle.IdentityPublicKey));
            var clientIdentity = Curve.decodePoint(clientIdentityBytes, 0);
            var clientSignedPreKeyBytes = NormalisePublicKey(Convert.FromBase64String(bundle.SignedPreKeyPublic));
            var clientSignedPreKey = Curve.decodePoint(clientSignedPreKeyBytes, 0);

            if (!Curve.verifySignature(clientIdentity, clientSignedPreKeyBytes, Convert.FromBase64String(bundle.SignedPreKeySignature)))
            {
                _logger.LogWarning("EncryptSignalPreKeyMessageAsync: invalid key signature for device {DeviceId}", recipientDeviceId);
                return ErrorResponse("Invalid device keys.", serverDevice.DeviceId);
            }

            var baseKey = Curve.generateKeyPair();
            byte[] secret =
            [
                .. Enumerable.Repeat((byte)0xFF, 32),
                .. Curve.calculateAgreement(clientSignedPreKey, serverIdentityPrivate),
                .. Curve.calculateAgreement(clientIdentity, baseKey.getPrivateKey()),
                .. Curve.calculateAgreement(clientSignedPreKey, baseKey.getPrivateKey()),
            ];

            var usesOneTimeKey = bundle.PreKeyId is not null && !string.IsNullOrEmpty(bundle.PreKeyPublic);
            if (usesOneTimeKey)
            {
                var oneTimeKey = Curve.decodePoint(NormalisePublicKey(Convert.FromBase64String(bundle.PreKeyPublic!)), 0);
                secret = [.. secret, .. Curve.calculateAgreement(oneTimeKey, baseKey.getPrivateKey())];
            }

            var (rootKey, receivingChain) = DeriveKeyPair(secret, new byte[32], "WhisperText");
            var ratchetKey = Curve.generateKeyPair();
            var (nextRootKey, sendingChain) = DeriveKeyPair(
                Curve.calculateAgreement(clientSignedPreKey, ratchetKey.getPrivateKey()), rootKey, "WhisperRatchet");

            state = new SignalDraState
            {
                DHSPublic = Convert.ToBase64String(ratchetKey.getPublicKey().serialize()),
                DHSPrivate = Convert.ToBase64String(ratchetKey.getPrivateKey().serialize()),
                DHR = Convert.ToBase64String(clientSignedPreKeyBytes),
                RK = Convert.ToBase64String(nextRootKey),
                CKr = Convert.ToBase64String(receivingChain),
                Cks = Convert.ToBase64String(sendingChain),
                IKLocalPublic = Convert.ToBase64String(serverIdentityPublic),
                IKRemotePublic = Convert.ToBase64String(clientIdentityBytes),
                Handshake = new SignalHandshake
                {
                    BaseKey = Convert.ToBase64String(baseKey.getPublicKey().serialize()),
                    PreKeyId = usesOneTimeKey ? bundle.PreKeyId : null,
                    SignedPreKeyId = bundle.SignedPreKeyId,
                    RegistrationId = serverDevice.RegistrationId,
                },
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "EncryptSignalPreKeyMessageAsync: cannot start a session with device {DeviceId}", recipientDeviceId);
            return ErrorResponse("Session could not be started.", serverDevice.DeviceId);
        }

        return await EncryptSignalNormalMessageAsync(
            serverDevice, state, recipientUserId, recipientDeviceId, plaintext, cancellationToken);
    }

    private static (byte[] First, byte[] Second) DeriveKeyPair(byte[] secret, byte[] salt, string info)
    {
        var derived = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 64, salt, Encoding.UTF8.GetBytes(info));
        return (derived[..32], derived[32..]);
    }

    // Adds the data that the device needs to open the new session.
    private static byte[] AddHandshake(byte[] message, SignalDraState state)
    {
        var handshake = state.Handshake!;
        return new PreKeySignalMessage(
            3,
            (uint)handshake.RegistrationId,
            handshake.PreKeyId is { } preKeyId ? new May<uint>((uint)preKeyId) : May<uint>.NoValue,
            (uint)handshake.SignedPreKeyId,
            Curve.decodePoint(Convert.FromBase64String(handshake.BaseKey), 0),
            new IdentityKey(Convert.FromBase64String(state.IKLocalPublic!), 0),
            new SignalMessage(message)).serialize();
    }

    // Encrypts a message of an existing Signal session.
    // The first response needs a new key pair and a new sending chain. The public key is sent along, so that the
    // client can do the same step.
    private async Task<EncryptedResponse> EncryptSignalNormalMessageAsync(
        DeviceEntity serverDevice,
        SignalDraState signalState,
        Guid recipientUserId,
        int recipientDeviceId,
        string plaintext,
        CancellationToken cancellationToken)
    {
        _logger.LogDebug(
            "EncryptSignalNormalMessageAsync: preparing Signal WhisperMessage for {RecipientUserId}/{RecipientDeviceId}",
            recipientUserId, recipientDeviceId);

        try
        {
            // First response of this session
            if (string.IsNullOrEmpty(signalState.Cks))
            {
                _logger.LogDebug(
                    "EncryptSignalNormalMessageAsync: Cks not set – performing initial DH ratchet for send chain " +
                    "(recipient {RecipientUserId}/{RecipientDeviceId})",
                    recipientUserId, recipientDeviceId);

                var newRatchetPair = Curve.generateKeyPair();
                var newDhsPub  = newRatchetPair.getPublicKey().serialize();
                var newDhsPriv = newRatchetPair.getPrivateKey().serialize();

                var dhr        = Convert.FromBase64String(signalState.DHR);
                var currentRk  = Convert.FromBase64String(signalState.RK);

                var dhSend = Curve.calculateAgreement(
                    Curve.decodePoint(dhr, 0),
                    Curve.decodePrivatePoint(newDhsPriv));

                var sendDerived = HKDF.DeriveKey(
                    HashAlgorithmName.SHA256,
                    ikm: dhSend,
                    outputLength: 64,
                    salt: currentRk,
                    info: Encoding.UTF8.GetBytes("WhisperRatchet"));

                signalState.RK         = Convert.ToBase64String(sendDerived[..32]);
                signalState.Cks        = Convert.ToBase64String(sendDerived[32..]);
                signalState.Ns         = 0;
                signalState.DHSPublic  = Convert.ToBase64String(newDhsPub);
                signalState.DHSPrivate = Convert.ToBase64String(newDhsPriv);

                _logger.LogDebug(
                    "EncryptSignalNormalMessageAsync: send-chain initialised (new ratchetKey={RatchetKeyLen}B)",
                    newDhsPub.Length);
            }

            var cks = Convert.FromBase64String(signalState.Cks!);
            var ns  = signalState.Ns;

            var messageKey = HMACSHA256.HashData(cks, new byte[] { 0x01 });

            var mkExpanded = HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                ikm: messageKey,
                outputLength: 80,
                salt: new byte[32],
                info: Encoding.UTF8.GetBytes("WhisperMessageKeys"));

            var cipherKey = mkExpanded[..32];
            var macKey    = mkExpanded[32..64];
            var iv        = mkExpanded[64..80];

            byte[] ciphertext;
            using (var aes = Aes.Create())
            {
                aes.Key     = cipherKey;
                aes.IV      = iv;
                aes.Mode    = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                using var encryptor = aes.CreateEncryptor();
                var plainBytes = Encoding.UTF8.GetBytes(plaintext);
                ciphertext = encryptor.TransformFinalBlock(plainBytes, 0, plainBytes.Length);
            }

            // Fields of WhisperMessage, written as protobuf
            var ratchetKeyBytes = Convert.FromBase64String(signalState.DHSPublic);
            using var protoStream = new MemoryStream();

            protoStream.WriteByte(0x0A); // Field 1: ratchetKey
            WriteVarint(protoStream, (ulong)ratchetKeyBytes.Length);
            protoStream.Write(ratchetKeyBytes, 0, ratchetKeyBytes.Length);

            protoStream.WriteByte(0x10); // Field 2: counter
            WriteVarint(protoStream, (ulong)ns);

            protoStream.WriteByte(0x18); // Field 3: previousCounter
            WriteVarint(protoStream, 0);

            protoStream.WriteByte(0x22); // Field 4: ciphertext
            WriteVarint(protoStream, (ulong)ciphertext.Length);
            protoStream.Write(ciphertext, 0, ciphertext.Length);

            var protoBytes = protoStream.ToArray();

            // The MAC contains the identity key of the server, then of the client. Only the first 8 bytes are used.
            const byte whisperVersion = 0x33; // Signal version 3

            var senderIkBytes   = !string.IsNullOrEmpty(signalState.IKLocalPublic)
                ? Convert.FromBase64String(signalState.IKLocalPublic)
                : Array.Empty<byte>();
            var receiverIkBytes = !string.IsNullOrEmpty(signalState.IKRemotePublic)
                ? Convert.FromBase64String(signalState.IKRemotePublic)
                : Array.Empty<byte>();

            var macPayloadLen = senderIkBytes.Length + receiverIkBytes.Length + 1 + protoBytes.Length;
            var macPayload    = new byte[macPayloadLen];
            var writePos      = 0;
            Buffer.BlockCopy(senderIkBytes,   0, macPayload, writePos, senderIkBytes.Length);   writePos += senderIkBytes.Length;
            Buffer.BlockCopy(receiverIkBytes, 0, macPayload, writePos, receiverIkBytes.Length); writePos += receiverIkBytes.Length;
            macPayload[writePos++] = whisperVersion;
            Buffer.BlockCopy(protoBytes, 0, macPayload, writePos, protoBytes.Length);

            var fullMac = HMACSHA256.HashData(macKey, macPayload);
            var mac8    = fullMac[..8];

            var whisper = new byte[1 + protoBytes.Length + 8];
            whisper[0] = whisperVersion;
            Buffer.BlockCopy(protoBytes, 0, whisper, 1,                    protoBytes.Length);
            Buffer.BlockCopy(mac8,       0, whisper, 1 + protoBytes.Length, 8);

            var nextCks = HMACSHA256.HashData(cks, new byte[] { 0x02 });
            signalState.Cks = Convert.ToBase64String(nextCks);
            signalState.Ns  = ns + 1;

            await _sessionService.StoreSessionAsync(
                serverDevice.Id, recipientUserId, recipientDeviceId,
                SerializeSignalState(signalState), cancellationToken);

            _logger.LogDebug(
                "EncryptSignalNormalMessageAsync: WhisperMessage built (counter={Counter}, payload={Len}B)",
                ns, whisper.Length);

            // The handshake is repeated until the device has answered, because a response can get lost.
            var startsSession = signalState.Handshake is not null;

            return new EncryptedResponse
            {
                Success        = true,
                Payload        = Convert.ToBase64String(startsSession ? AddHandshake(whisper, signalState) : whisper),
                MessageType    = startsSession ? MessageTypePreKeyWhisper : MessageTypeNormal,
                ServerDeviceId = serverDevice.DeviceId,
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "EncryptSignalNormalMessageAsync: failed to build WhisperMessage for {RecipientUserId}/{RecipientDeviceId}",
                recipientUserId, recipientDeviceId);
            return ErrorResponse("Signal send failed.", serverDevice.DeviceId);
        }
    }

    private static void WriteVarint(System.IO.Stream ms, ulong value)
    {
        while (value >= 0x80)
        {
            ms.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }
        ms.WriteByte((byte)value);
    }

    // Rejects Base64, unknown message types and messages without a session.
    public static void ValidateEncryptionState(EncryptionContext ctx)
    {
        if (ctx.IsBase64Payload && ctx.IsDraSession)
        {
            throw new EncryptionValidationException(
                $"[{ctx.Operation}] Base64 payload detected for an active DRA session. " +
                "The client must send a proper Double Ratchet encrypted message.");
        }

        if (ctx.Operation == "decrypt"
            && ctx.MessageType != MessageTypePreKey
            && ctx.MessageType != MessageTypeNormal
            && ctx.MessageType != MessageTypePreKeyWhisper)
        {
            throw new EncryptionValidationException(
                $"[{ctx.Operation}] Unsupported messageType={ctx.MessageType}. " +
                $"Only {MessageTypePreKey} (PreKey), {MessageTypeNormal} (Normal), and {MessageTypePreKeyWhisper} (PreKeyWhisper) are supported.");
        }

        if (ctx.Operation == "decrypt"
            && ctx.MessageType == MessageTypeNormal
            && !ctx.IsDraSession)
        {
            throw new EncryptionValidationException(
                $"[{ctx.Operation}] Type-{MessageTypeNormal} message received but no active DRA session exists. " +
                "The client must initiate a new session by sending a PreKey message first.");
        }

        // Only a warning, the caller decides what to do.
        if (ctx.ChainKeyRotationAttempted && !ctx.ChainKeyRotationSucceeded)
        {
            throw new EncryptionValidationException(
                $"[{ctx.Operation}] Double Ratchet chain-key rotation failed. " +
                "The session may be corrupted. Consider resetting the session.");
        }
    }

    // Null if the server has no device yet.
    private async Task<DeviceEntity?> GetServerDeviceEntityAsync(CancellationToken cancellationToken)
    {
        var cfg = await _dbContext.ServerConfigs
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);

        if (cfg is null) return null;

        return await _dbContext.Devices
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.DeviceId == cfg.ServerDeviceId, cancellationToken);
    }

    private static string SerializeState(DoubleRatchetState state)
        => JsonSerializer.Serialize(state, s_jsonOptions);

    // False for old sessions that are not JSON.
    private static bool TryParseDoubleRatchetState(
        string sessionRecord,
        out DoubleRatchetState? state)
    {
        state = null;
        if (string.IsNullOrWhiteSpace(sessionRecord)) return false;
        try
        {
            state = JsonSerializer.Deserialize<DoubleRatchetState>(sessionRecord, s_jsonOptions);
            return state is not null && !string.IsNullOrEmpty(state.RK);
        }
        catch
        {
            return false;
        }
    }

    // Brings a public key into one format:
    // Curve25519 with 33 bytes (starting with 0x05), P-256 with 64 bytes.
    private static byte[] NormalisePublicKey(byte[] key)
    {
        return key.Length switch
        {
            33 when key[0] == 0x05 => key,                      // Curve25519
            32 => new byte[] { 0x05 }.Concat(key).ToArray(),    // Curve25519 without the first byte
            64 => key,                                           // P-256
            65 when key[0] == 0x04 => key[1..],                 // P-256 with its first byte
            _ => ExtractRawPublicKeyFromSpki(key),               // DER format
        };
    }

    private static bool IsCurve25519Key(byte[] key) =>
        key.Length == 32 || (key.Length == 33 && key[0] == 0x05);

    // Returns the 32 bytes of a P-256 private key.
    private static byte[] NormalisePrivateKey(byte[] key)
    {
        if (key.Length == 32) return key;
        return ExtractRawPrivateKeyFromDer(key);
    }

    // Reads the 64 bytes of a P-256 public key from the DER format.
    private static byte[] ExtractRawPublicKeyFromSpki(byte[] spki)
    {
        try
        {
            using var ecdh = ECDiffieHellman.Create();
            ecdh.ImportSubjectPublicKeyInfo(spki, out _);
            var p = ecdh.ExportParameters(includePrivateParameters: false);
            var raw = new byte[64];
            p.Q.X!.CopyTo(raw, 0);
            p.Q.Y!.CopyTo(raw, 32);
            return raw;
        }
        catch (Exception ex)
        {
            throw new CryptographicException(
                $"Cannot extract raw public key from SPKI blob ({spki.Length} bytes).", ex);
        }
    }

    // Reads the 32 bytes of a P-256 private key from the DER format.
    private static byte[] ExtractRawPrivateKeyFromDer(byte[] der)
    {
        try
        {
            using var ec = ECDiffieHellman.Create();
            ec.ImportPkcs8PrivateKey(der, out _);
            var p = ec.ExportParameters(includePrivateParameters: true);
            return p.D!;
        }
        catch { /* Not PKCS#8, try the next format. */ }

        try
        {
            using var ec = ECDiffieHellman.Create();
            ec.ImportECPrivateKey(der, out _);
            var p = ec.ExportParameters(includePrivateParameters: true);
            return p.D!;
        }
        catch (Exception ex)
        {
            throw new CryptographicException(
                $"Cannot extract raw private key D scalar from DER blob ({der.Length} bytes).", ex);
        }
    }

    private static string SerializeRatchetMessageAsBase64(RatchetMessage message)
    {
        var json = JsonSerializer.Serialize(message, s_jsonOptions);
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
    }

    private static EncryptedResponse ErrorResponse(string error, int serverDeviceId) =>
        new()
        {
            Success = false,
            Payload = string.Empty,
            Error = error,
            MessageType = 0,
            ServerDeviceId = serverDeviceId,
        };

    // A Signal session, stored as JSON with a prefix in SessionEntity.SessionRecord.
    private sealed class SignalDraState
    {
        private const string Sentinel = "signal_dra_v1:";

        public string DHSPublic  { get; set; } = string.Empty;
        public string DHSPrivate { get; set; } = string.Empty;
        public string DHR        { get; set; } = string.Empty;
        public string RK         { get; set; } = string.Empty;
        public string? CKr       { get; set; }
        public int Nr            { get; set; }
        public string? Cks       { get; set; }
        public int Ns            { get; set; }
        // Identity key of the server, part of the MAC
        public string? IKLocalPublic  { get; set; }
        // Identity key of the client, part of the MAC
        public string? IKRemotePublic { get; set; }
        // Set until the device has answered in a session that the server started.
        public SignalHandshake? Handshake { get; set; }

        public static bool TryParse(string record, out SignalDraState? state)
        {
            state = null;
            if (!record.StartsWith(Sentinel, StringComparison.Ordinal)) return false;
            try
            {
                state = JsonSerializer.Deserialize<SignalDraState>(
                    record[Sentinel.Length..],
                    new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
                return state is not null;
            }
            catch { return false; }
        }

        public string Serialize()
        {
            var json = JsonSerializer.Serialize(this,
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
            return Sentinel + json;
        }
    }

    private sealed class SignalHandshake
    {
        public string BaseKey { get; set; } = string.Empty;
        public int? PreKeyId { get; set; }
        public int SignedPreKeyId { get; set; }
        public int RegistrationId { get; set; }
    }

    private static string SerializeSignalState(SignalDraState state) => state.Serialize();

    // Message of an existing Signal session (type 2)
    private async Task<string?> DecryptSignalNormalMessageAsync(
        DeviceEntity serverDevice,
        SignalDraState signalState,
        EncryptedEnvelope envelope,
        byte[] cipherBytes,
        CancellationToken cancellationToken)
    {
        // If it is not a Signal message, the content is used directly.
        byte[]? innerCiphertext = null;
        byte[]? ratchetKeyBytes = null;
        int counter = signalState.Nr;

        if (SignalWireFormat.TryParseWhisperMessage(cipherBytes, out var whisper) && whisper?.Ciphertext != null)
        {
            innerCiphertext = whisper.Ciphertext;
            ratchetKeyBytes = whisper.RatchetKey;
            counter = whisper.Counter;
        }

        if (innerCiphertext is null)
        {
            _logger.LogWarning("DecryptSignalNormal: cannot parse WhisperMessage (senderId={SenderId})", envelope.SenderId);
            return null;
        }

        // A new key of the sender means a new receiving chain.
        byte[] receivingChainKey;
        byte[] spkPrivateRaw = Convert.FromBase64String(signalState.DHSPrivate);
        byte[] currentRootKey = Convert.FromBase64String(signalState.RK);

        bool needsRatchet = ratchetKeyBytes != null
            && Convert.ToBase64String(NormalisePublicKey(ratchetKeyBytes)) != signalState.DHR;

        if (needsRatchet && ratchetKeyBytes != null)
        {
            try
            {
                var ratchetPub = NormalisePublicKey(ratchetKeyBytes);
                var dhRatchet = Curve.calculateAgreement(
                    Curve.decodePoint(ratchetPub, 0),
                    Curve.decodePrivatePoint(spkPrivateRaw));

                var derived = HKDF.DeriveKey(
                    HashAlgorithmName.SHA256,
                    ikm: dhRatchet,
                    outputLength: 64,
                    salt: currentRootKey,
                    info: Encoding.UTF8.GetBytes("WhisperRatchet"));
                currentRootKey    = derived[..32];
                receivingChainKey = derived[32..];
                signalState.DHR = Convert.ToBase64String(ratchetPub);
                signalState.RK  = Convert.ToBase64String(currentRootKey);
                signalState.Nr  = 0;
                // The next response needs a new sending chain.
                signalState.Cks = null;
                signalState.Ns  = 0;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "DecryptSignalNormal: DH ratchet step failed (senderId={SenderId})", envelope.SenderId);
                return null;
            }
        }
        else if (signalState.CKr is not null)
        {
            receivingChainKey = Convert.FromBase64String(signalState.CKr);
        }
        else
        {
            _logger.LogWarning("DecryptSignalNormal: no receiving chain key available (senderId={SenderId})", envelope.SenderId);
            return null;
        }

        if (counter - (long)signalState.Nr > MaxSkippedMessages)
        {
            _logger.LogWarning("DecryptSignalNormal: message counter is too high (senderId={SenderId})", envelope.SenderId);
            return null;
        }

        // Skips the keys of missing messages.
        for (var i = signalState.Nr; i < counter; i++)
            receivingChainKey = HMACSHA256.HashData(receivingChainKey, new byte[] { 0x02 });

        byte[] messageKey = HMACSHA256.HashData(receivingChainKey, new byte[] { 0x01 });

        byte[] cipherKey;
        byte[] macKey;
        byte[] iv;
        try
        {
            var mkExpanded = HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                ikm: messageKey,
                outputLength: 80,
                salt: new byte[32],
                info: Encoding.UTF8.GetBytes("WhisperMessageKeys"));
            cipherKey = mkExpanded[..32];
            macKey    = mkExpanded[32..64];
            iv        = mkExpanded[64..80];
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DecryptSignalNormal: key expansion failed (senderId={SenderId})", envelope.SenderId);
            return null;
        }

        string? plaintext;
        try
        {
            if (signalState.IKRemotePublic is null || signalState.IKLocalPublic is null
                || !HasValidMac(cipherBytes, macKey,
                    Convert.FromBase64String(signalState.IKRemotePublic),
                    Convert.FromBase64String(signalState.IKLocalPublic)))
            {
                throw new CryptographicException("The message was changed or the keys do not match.");
            }

            using var aes = Aes.Create();
            aes.Key = cipherKey;
            aes.IV  = iv;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            using var decryptor = aes.CreateDecryptor();
            var plaintextBytes = decryptor.TransformFinalBlock(innerCiphertext, 0, innerCiphertext.Length);
            plaintext = Encoding.UTF8.GetString(plaintextBytes);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "DecryptSignalNormal: decrypt failed (senderId={SenderId})", envelope.SenderId);

            // Without the broken session, the client has to start a new one.
            var corruptSession = await _sessionService.GetSessionAsync(
                serverDevice.Id, envelope.SenderId, envelope.SenderDeviceId, cancellationToken);
            if (corruptSession is not null)
            {
                await _sessionService.DeleteSessionAsync(corruptSession.Id, cancellationToken);
                _logger.LogInformation(
                    "DecryptSignalNormal: deleted corrupt session for senderId={SenderId} to force re-handshake.",
                    envelope.SenderId);
            }
            return null;
        }

        var nextCkr = HMACSHA256.HashData(receivingChainKey, new byte[] { 0x02 });
        signalState.CKr = Convert.ToBase64String(nextCkr);
        signalState.Nr  = counter + 1;
        signalState.Handshake = null;

        await _sessionService.StoreSessionAsync(
            serverDevice.Id, envelope.SenderId, envelope.SenderDeviceId,
            SerializeSignalState(signalState), cancellationToken);

        return plaintext;
    }
}
