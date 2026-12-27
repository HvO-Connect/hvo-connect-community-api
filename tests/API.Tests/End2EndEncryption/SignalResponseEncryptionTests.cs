using System.Text;
using API.Data.Encryption;
using API.Data.Encryption.DTOs;
using API.Services.Encryption;
using API.Services.Encryption.DoubleRatchet;
using libsignal;
using libsignal.ecc;
using libsignal.protocol;
using libsignal.state;
using libsignal.state.impl;
using libsignal.util;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace API.Tests.End2EndEncryption;

// Checks with a real Signal client that every response is encrypted. Like the app, it names the server as recipient.
public class SignalResponseEncryptionTests
{
    private const int ServerDeviceId = 1;
    private const int ClientDeviceId = 4711;
    private const int SignedPreKeyId = 1;
    private const int PreKeyId = 50;

    private readonly Guid _serverUserId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _serverEntityId = Guid.NewGuid();
    private readonly ApplicationDbContext _db;
    private readonly Mock<IDeviceService> _devices = new();
    private readonly EncryptionService _service;
    private readonly ECKeyPair _serverSignedPreKey = Curve.generateKeyPair();
    private readonly IdentityKeyPair _serverIdentity = KeyHelper.generateIdentityKeyPair();

    public SignalResponseEncryptionTests()
    {
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

        _db.ServerConfigs.Add(new ServerConfig { ServerDeviceId = ServerDeviceId });
        _db.Devices.Add(new DeviceEntity
        {
            Id = _serverEntityId,
            UserId = _serverUserId,
            DeviceId = ServerDeviceId,
            RegistrationId = 99,
            IdentityPublicKey = Base64(_serverIdentity.getPublicKey().serialize()),
            IdentityPrivateKey = Base64(_serverIdentity.getPrivateKey().serialize()),
            SignedPreKeyId = 1,
            SignedPreKeyPublic = Base64(_serverSignedPreKey.getPublicKey().serialize()),
            SignedPreKeyPrivate = Base64(_serverSignedPreKey.getPrivateKey().serialize()),
            SignedPreKeySignature = "",
        });
        _db.SaveChanges();

        _devices.Setup(d => d.GetIdentityKeyAsync(_serverEntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Base64(_serverIdentity.getPublicKey().serialize()), Base64(_serverIdentity.getPrivateKey().serialize())));
        _devices.Setup(d => d.GetSignedPreKeyAsync(_serverEntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Base64(_serverSignedPreKey.getPublicKey().serialize()), Base64(_serverSignedPreKey.getPrivateKey().serialize())));

        _service = new EncryptionService(_db, new SessionService(_db, NullLogger<SessionService>.Instance),
            _devices.Object, new DoubleRatchetService(), NullLogger<EncryptionService>.Instance,
            new SessionLockManager());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FirstResponseIsEncryptedBeforeTheClientSentAnything(bool withOneTimeKey)
    {
        var client = Register(withOneTimeKey);

        var response = await Encrypt("{\"name\":\"Größe\"}");

        Assert.Equal(EncryptionService.MessageTypePreKeyWhisper, response.MessageType);
        Assert.DoesNotContain("name", Encoding.UTF8.GetString(Convert.FromBase64String(response.Payload)));
        Assert.Equal("{\"name\":\"Größe\"}", client.Decrypt(response));
    }

    [Fact]
    public async Task ClientCanAnswerAndReadFurtherResponses()
    {
        var client = Register();

        for (var round = 0; round < 3; round++)
        {
            Assert.Equal($"a{round}", client.Decrypt(await Encrypt($"a{round}")));
            Assert.Equal($"b{round}", client.Decrypt(await Encrypt($"b{round}")));
            Assert.Equal($"c{round}", await Decrypt(client.Encrypt($"c{round}")));
        }
    }

    [Fact]
    public async Task ResponseIsReadableWhenTheFirstOneWasLost()
    {
        var client = Register();

        await Encrypt("lost");
        var second = await Encrypt("second");

        Assert.Equal("second", client.Decrypt(second));
    }

    [Fact]
    public async Task NormalMessagesAreUsedAfterTheClientAnswered()
    {
        var client = Register();
        client.Decrypt(await Encrypt("first"));
        await Decrypt(client.Encrypt("answer"));

        var response = await Encrypt("next");

        Assert.Equal(EncryptionService.MessageTypeNormal, response.MessageType);
        Assert.Equal("next", client.Decrypt(response));
    }

    [Fact]
    public async Task ClientMayStartItsOwnSession()
    {
        var client = Register();
        client.StartSession(_serverIdentity, _serverSignedPreKey);

        Assert.Equal("hello", await Decrypt(client.Encrypt("hello")));
        Assert.Equal("reply", client.Decrypt(await Encrypt("reply")));
    }

    [Fact]
    public async Task ReadsWorkWhileTheClientAlreadyPreparedItsOwnSession()
    {
        var client = Register();
        client.StartSession(_serverIdentity, _serverSignedPreKey);

        Assert.Equal("read", client.Decrypt(await Encrypt("read")));
        Assert.Equal("write", await Decrypt(client.Encrypt("write")));
        Assert.Equal("reply", client.Decrypt(await Encrypt("reply")));
    }

    [Fact]
    public async Task NewKeysReplaceAnOldSession()
    {
        var oldClient = Register();
        oldClient.Decrypt(await Encrypt("old"));

        var newClient = Register();

        Assert.Equal("new", newClient.Decrypt(await Encrypt("new")));
    }

    [Theory]
    [InlineData("legacy")]
    [InlineData("")]
    public async Task UnreadableSessionIsReplaced(string record)
    {
        var client = Register();
        await StoreSession(record);

        Assert.Equal("data", client.Decrypt(await Encrypt("data")));
    }

    [Fact]
    public async Task ResponseWithoutDeviceKeysFailsAndContainsNoData()
    {
        var response = await Encrypt("secret");

        Assert.False(response.Success);
        Assert.Equal(string.Empty, response.Payload);
        Assert.False(await _service.CanEncryptAsync(_serverUserId, ClientDeviceId, _userId));
    }

    [Fact]
    public async Task KeysOfAnotherUserAreNotUsed()
    {
        Register();

        Assert.False(await _service.CanEncryptAsync(_serverUserId, ClientDeviceId, Guid.NewGuid()));
        Assert.True(await _service.CanEncryptAsync(_serverUserId, ClientDeviceId, _userId));
    }

    [Fact]
    public async Task KeysWithAWrongSignatureAreRejected()
    {
        Register(signature: new byte[64]);

        var response = await Encrypt("secret");

        Assert.False(response.Success);
        Assert.Equal(string.Empty, response.Payload);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(2, null)]
    [InlineData(2, "legacy")]
    public async Task Base64RequestsAreRejected(int messageType, string? record)
    {
        Register();
        if (record is not null) await StoreSession(record);

        var result = await _service.DecryptAsync(new EncryptedEnvelope
        {
            SenderId = _serverUserId, SenderDeviceId = ClientDeviceId,
            RecipientId = _serverUserId, RecipientDeviceId = ServerDeviceId,
            MessageType = messageType, Ciphertext = Base64(Encoding.UTF8.GetBytes("{}")),
            Timestamp = DateTimeOffset.UtcNow
        });

        Assert.Null(result);
    }

    private const string LongText = "{\"text\":\"a text that is long enough to fill several blocks of the cipher, so that changes are possible\"}";

    [Theory]
    [InlineData(true, 40)]
    [InlineData(true, 1)]
    [InlineData(false, 40)]
    [InlineData(false, 1)]
    public async Task ChangedMessageIsRejectedAndANewSessionWorks(bool firstMessage, int positionFromEnd)
    {
        var client = Register();
        if (firstMessage) client.StartSession(_serverIdentity, _serverSignedPreKey);
        else client.Decrypt(await Encrypt("first"));
        var message = client.Encrypt(LongText);

        Assert.Null(await Decrypt(Change(message, positionFromEnd)));
        client.StartSession(_serverIdentity, _serverSignedPreKey);
        Assert.Equal(LongText, await Decrypt(client.Encrypt(LongText)));
        Assert.Equal("reply", client.Decrypt(await Encrypt("reply")));
    }

    [Fact]
    public async Task RepeatedMessageIsRejectedAndANewSessionWorks()
    {
        var client = Register();
        client.Decrypt(await Encrypt("first"));
        var message = client.Encrypt("once");

        Assert.Equal("once", await Decrypt(message));
        Assert.Null(await Decrypt(message));
        client.StartSession(_serverIdentity, _serverSignedPreKey);
        Assert.Equal("next", await Decrypt(client.Encrypt("next")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SessionWithForeignKeysIsRejected(bool hasSession)
    {
        var client = Register();
        if (hasSession) client.Decrypt(await Encrypt("first"));
        var stranger = new TestClient(_serverUserId);
        stranger.StartSession(_serverIdentity, _serverSignedPreKey);

        Assert.Null(await Decrypt(stranger.Encrypt("forged")));
        if (hasSession) Assert.Equal("real", await Decrypt(client.Encrypt("real")));
    }

    [Fact]
    public async Task MessageOfAnUnregisteredDeviceIsRejected()
    {
        var client = new TestClient(_serverUserId);
        client.StartSession(_serverIdentity, _serverSignedPreKey);

        Assert.Null(await Decrypt(client.Encrypt("unknown")));
    }

    [Fact]
    public async Task OldSessionOfADeviceWithNewKeysIsRejected()
    {
        var oldClient = Register();
        oldClient.Decrypt(await Encrypt("old"));
        Register();

        Assert.Null(await Decrypt(oldClient.Encrypt("old keys")));
    }

    [Fact]
    public async Task OtherUserCannotUseOrRemoveTheSession()
    {
        var client = Register();
        client.Decrypt(await Encrypt("first"));
        var message = client.Encrypt("mine");

        Assert.Null(await _service.DecryptAsync(message, Guid.NewGuid()));
        Assert.Null(await _service.DecryptAsync(Change(message, 1), Guid.NewGuid()));
        Assert.Equal("mine", await Decrypt(message));
    }

    [Fact]
    public async Task MessageWithAVeryHighCounterIsRejectedQuickly()
    {
        var client = Register();
        client.Decrypt(await Encrypt("first"));
        var message = client.Encrypt("text");
        var bytes = Convert.FromBase64String(message.Ciphertext);
        // Version, key (35 bytes), then the counter
        Assert.Equal(0x10, bytes[36]);
        byte[] changed = [.. bytes[..37], 0xFF, 0xFF, 0xFF, 0xFF, 0x07, .. bytes[38..]];

        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Null(await Decrypt(WithBytes(message, changed)));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
    }

    private Task<string?> Decrypt(EncryptedEnvelope envelope) => _service.DecryptAsync(envelope, _userId);

    // Changes one byte of the inner message. The last 8 bytes are the MAC.
    private static EncryptedEnvelope Change(EncryptedEnvelope envelope, int positionFromEnd)
    {
        var bytes = Convert.FromBase64String(envelope.Ciphertext);
        var inner = envelope.MessageType == 3
            ? new PreKeySignalMessage(bytes).getSignalMessage().serialize()
            : bytes;
        var start = bytes.AsSpan().IndexOf(inner);
        bytes[start + inner.Length - positionFromEnd] ^= 1;
        return WithBytes(envelope, bytes);
    }

    private static EncryptedEnvelope WithBytes(EncryptedEnvelope envelope, byte[] bytes) =>
        new()
        {
            SenderId = envelope.SenderId, SenderDeviceId = envelope.SenderDeviceId,
            RecipientId = envelope.RecipientId, RecipientDeviceId = envelope.RecipientDeviceId,
            MessageType = envelope.MessageType, Ciphertext = Base64(bytes), Timestamp = envelope.Timestamp
        };

    private static string Base64(byte[] bytes) => Convert.ToBase64String(bytes);

    private Task<EncryptedResponse> Encrypt(string text) =>
        _service.EncryptAsync(_serverUserId, ClientDeviceId, text, _userId);

    private Task StoreSession(string record) => new SessionService(_db, NullLogger<SessionService>.Instance)
        .StoreSessionAsync(_serverEntityId, _serverUserId, ClientDeviceId, record);

    private TestClient Register(bool withOneTimeKey = true, byte[]? signature = null)
    {
        var client = new TestClient(_serverUserId);
        _db.Devices.RemoveRange(_db.Devices.Where(d => d.UserId == _userId));
        var bundle = client.Bundle(_userId, withOneTimeKey, signature);
        _db.Devices.Add(new DeviceEntity
        {
            Id = Guid.NewGuid(), UserId = _userId, DeviceId = ClientDeviceId, RegistrationId = bundle.RegistrationId,
            IdentityPublicKey = bundle.IdentityPublicKey, SignedPreKeyId = bundle.SignedPreKeyId,
            SignedPreKeyPublic = bundle.SignedPreKeyPublic, SignedPreKeySignature = bundle.SignedPreKeySignature,
            IsActive = true
        });
        _db.SaveChanges();
        _devices.Setup(d => d.GetPreKeyBundleAsync(_userId, ClientDeviceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(bundle);
        return client;
    }

    // Uses the Signal library like the app.
    private sealed class TestClient(Guid serverUserId)
    {
        private readonly InMemorySignalProtocolStore _store = new(KeyHelper.generateIdentityKeyPair(), 1234);
        private readonly SignalProtocolAddress _server = new(serverUserId.ToString(), ServerDeviceId);

        public PreKeyBundleResponse Bundle(Guid userId, bool withOneTimeKey, byte[]? signature)
        {
            var signed = Curve.generateKeyPair();
            var oneTime = Curve.generateKeyPair();
            var identity = _store.GetIdentityKeyPair();
            signature ??= Curve.calculateSignature(identity.getPrivateKey(), signed.getPublicKey().serialize());
            _store.StoreSignedPreKey(SignedPreKeyId, new SignedPreKeyRecord(SignedPreKeyId, 0, signed, signature));
            _store.StorePreKey(PreKeyId, new PreKeyRecord(PreKeyId, oneTime));
            return new PreKeyBundleResponse
            {
                UserId = userId, DeviceId = ClientDeviceId, RegistrationId = 1234,
                IdentityPublicKey = Base64(identity.getPublicKey().serialize()),
                SignedPreKeyId = SignedPreKeyId,
                SignedPreKeyPublic = Base64(signed.getPublicKey().serialize()),
                SignedPreKeySignature = Base64(signature),
                PreKeyId = withOneTimeKey ? PreKeyId : null,
                PreKeyPublic = withOneTimeKey ? Base64(oneTime.getPublicKey().serialize()) : null
            };
        }

        public void StartSession(IdentityKeyPair identity, ECKeyPair signedPreKey) =>
            new SessionBuilder(_store, _server).process(new PreKeyBundle(99, ServerDeviceId, 0, null, 1,
                signedPreKey.getPublicKey(),
                Curve.calculateSignature(identity.getPrivateKey(), signedPreKey.getPublicKey().serialize()),
                identity.getPublicKey()));

        public string Decrypt(EncryptedResponse response)
        {
            Assert.True(response.Success, response.Error);
            var bytes = Convert.FromBase64String(response.Payload);
            var cipher = new SessionCipher(_store, _server);
            return Encoding.UTF8.GetString(response.MessageType switch
            {
                3 => cipher.decrypt(new PreKeySignalMessage(bytes)),
                2 => cipher.decrypt(new SignalMessage(bytes)),
                _ => throw new InvalidOperationException($"The app cannot read type {response.MessageType}")
            });
        }

        public EncryptedEnvelope Encrypt(string text)
        {
            var message = new SessionCipher(_store, _server).encrypt(Encoding.UTF8.GetBytes(text));
            return new EncryptedEnvelope
            {
                SenderId = serverUserId, SenderDeviceId = ClientDeviceId,
                RecipientId = serverUserId, RecipientDeviceId = ServerDeviceId,
                MessageType = (int)message.getType(), Ciphertext = Base64(message.serialize()),
                Timestamp = DateTimeOffset.UtcNow
            };
        }
    }
}
