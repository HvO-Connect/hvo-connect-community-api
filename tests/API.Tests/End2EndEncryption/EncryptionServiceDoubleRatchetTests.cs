using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using API.Data.Encryption;
using API.Data.Encryption.DTOs;
using API.Services.Encryption;
using API.Services.Encryption.DoubleRatchet;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace API.Tests.End2EndEncryption;

public class EncryptionServiceDoubleRatchetTests
{
    // The service uses camelCase, so the tests must do the same.
    private static readonly JsonSerializerOptions s_camelCase = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };
    private readonly Mock<ISessionService> _sessionServiceMock;
    private readonly Mock<IDeviceService> _deviceServiceMock;
    private readonly Mock<IDoubleRatchetService> _doubleRatchetMock;
    private readonly Mock<ILogger<EncryptionService>> _loggerMock;
    private readonly ApplicationDbContext _dbContext;
    private readonly EncryptionService _service;

    public EncryptionServiceDoubleRatchetTests()
    {
        _sessionServiceMock = new Mock<ISessionService>();
        _deviceServiceMock = new Mock<IDeviceService>();
        _doubleRatchetMock = new Mock<IDoubleRatchetService>();
        _loggerMock = new Mock<ILogger<EncryptionService>>();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        _dbContext = new ApplicationDbContext(options);

        _dbContext.ServerConfigs.Add(new ServerConfig { ServerDeviceId = 1 });
        _dbContext.Devices.Add(new DeviceEntity
        {
            Id = Guid.NewGuid(),
            DeviceId = 1,
            UserId = Guid.NewGuid(),
            IdentityPublicKey = "server_pub",
            SignedPreKeyPublic = "spk_pub",
            SignedPreKeySignature = "sig"
        });
        _dbContext.SaveChanges();

        _service = new EncryptionService(
            _dbContext,
            _sessionServiceMock.Object,
            _deviceServiceMock.Object,
            _doubleRatchetMock.Object,
            _loggerMock.Object,
            new API.Services.Encryption.SessionLockManager());
    }

    [Fact]
    public async Task DecryptAsync_WithPreKeyMessage_ShouldInitializeReceiverAndStoreSession()
    {
        var senderId = Guid.NewGuid();
        var senderDeviceId = 123;
        var preKeyMsg = new PreKeyRatchetMessage
        {
            BaseKey = Convert.ToBase64String(new byte[64]),
            Message = new RatchetMessage { PN = 0, N = 0, Ciphertext = "inner_cipher" }
        };
        var envelope = new EncryptedEnvelope
        {
            SenderId = senderId,
            SenderDeviceId = senderDeviceId,
            RecipientId = Guid.NewGuid(),
            RecipientDeviceId = 1,
            MessageType = 1,
            Ciphertext = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(preKeyMsg, s_camelCase))),
            Timestamp = DateTimeOffset.UtcNow
        };

        _deviceServiceMock.Setup(x => x.GetSignedPreKeyAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Convert.ToBase64String(new byte[64]), Convert.ToBase64String(new byte[32])));

        _doubleRatchetMock.Setup(x => x.ComputeDH(It.IsAny<byte[]>(), It.IsAny<byte[]>(), It.IsAny<byte[]>()))
            .Returns(new byte[32]);

        _doubleRatchetMock.Setup(x => x.InitializeReceiver(It.IsAny<byte[]>(), It.IsAny<byte[]>(), It.IsAny<byte[]>()))
            .Returns((new DoubleRatchetState { RK = "root_key" }, new byte[32]));

        _doubleRatchetMock.Setup(x => x.Decrypt(It.IsAny<DoubleRatchetState>(), It.IsAny<string>()))
            .Returns((new DoubleRatchetState { RK = "new_root_key" }, "decrypted_plaintext"));

        var result = await _service.DecryptAsync(envelope);

        Assert.Equal("decrypted_plaintext", result);
        _sessionServiceMock.Verify(x => x.StoreSessionAsync(
            It.IsAny<Guid>(), senderId, senderDeviceId, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DecryptAsync_WithNormalMessage_ShouldDecryptAndAdvanceChain()
    {
        var senderId = Guid.NewGuid();
        var senderDeviceId = 123;
        var envelope = new EncryptedEnvelope
        {
            SenderId = senderId,
            SenderDeviceId = senderDeviceId,
            RecipientId = Guid.NewGuid(),
            RecipientDeviceId = 1,
            MessageType = 2,
            Ciphertext = Convert.ToBase64String(new byte[10]),
            Timestamp = DateTimeOffset.UtcNow
        };

        var existingState = new DoubleRatchetState { RK = "root_key" };
        var session = new SessionEntity
        {
            SessionRecord = JsonSerializer.Serialize(existingState, s_camelCase)
        };

        _sessionServiceMock.Setup(x => x.GetSessionAsync(It.IsAny<Guid>(), senderId, senderDeviceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(session);

        _doubleRatchetMock.Setup(x => x.Decrypt(It.IsAny<DoubleRatchetState>(), It.IsAny<string>()))
            .Returns((new DoubleRatchetState { RK = "advanced_root_key" }, "decrypted_normal"));

        var result = await _service.DecryptAsync(envelope);

        Assert.Equal("decrypted_normal", result);
        _sessionServiceMock.Verify(x => x.StoreSessionAsync(
            It.IsAny<Guid>(), senderId, senderDeviceId, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task EncryptAsync_NoSession_ShouldCreatePreKeyMessage()
    {
        var recipientId = Guid.NewGuid();
        var recipientDeviceId = 456;
        var plaintext = "hello world";

        _sessionServiceMock.Setup(x => x.GetSessionAsync(It.IsAny<Guid>(), recipientId, recipientDeviceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((SessionEntity?)null);

        _deviceServiceMock.Setup(x => x.GetPreKeyBundleAsync(recipientId, recipientDeviceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PreKeyBundleResponse
            {
                UserId = recipientId,
                DeviceId = recipientDeviceId,
                IdentityPublicKey = "id_key",
                SignedPreKeyPublic = Convert.ToBase64String(new byte[64]),
                SignedPreKeySignature = "sig",
                SignedPreKeyId = 1,
                RegistrationId = 123
            });

        _doubleRatchetMock.Setup(x => x.GenerateDHKeyPair())
            .Returns((new byte[64], new byte[32]));

        _doubleRatchetMock.Setup(x => x.ComputeDH(It.IsAny<byte[]>(), It.IsAny<byte[]>(), It.IsAny<byte[]>()))
            .Returns(new byte[32]);

        _doubleRatchetMock.Setup(x => x.InitializeSender(It.IsAny<byte[]>(), It.IsAny<byte[]>()))
            .Returns(new DoubleRatchetState { RK = "root_key" });

        _doubleRatchetMock.Setup(x => x.Encrypt(It.IsAny<DoubleRatchetState>(), It.IsAny<string>()))
            .Returns((new DoubleRatchetState { RK = "new_root_key" }, Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("{}"))));

        var result = await _service.EncryptAsync(recipientId, recipientDeviceId, plaintext);

        Assert.True(result.Success);
        Assert.Equal(1, result.MessageType);
        _sessionServiceMock.Verify(x => x.StoreSessionAsync(
            It.IsAny<Guid>(), recipientId, recipientDeviceId, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}

// With the real DoubleRatchetService instead of a mock

// Creates the service with a test database and a device for the server.
file static class EncryptionServiceTestHarness
{
    public static (EncryptionService Service, ApplicationDbContext Db, Guid ServerId)
        Create(string dbName)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new ApplicationDbContext(options);

        var dra = new DoubleRatchetService();
        var (serverPub, serverPriv) = dra.GenerateDHKeyPair();

        var serverId = Guid.NewGuid();
        db.ServerConfigs.Add(new ServerConfig { ServerDeviceId = 1 });
        db.Devices.Add(new DeviceEntity
        {
            Id = serverId,
            DeviceId = 1,
            UserId = Guid.NewGuid(),
            IdentityPublicKey = Convert.ToBase64String(serverPub),
            IdentityPrivateKey = Convert.ToBase64String(serverPriv),
            SignedPreKeyPublic = Convert.ToBase64String(serverPub),
            SignedPreKeyPrivate = Convert.ToBase64String(serverPriv),
            SignedPreKeySignature = Convert.ToBase64String(new byte[64]),
        });
        db.SaveChanges();

        var sessionSvc = new SessionService(db, Mock.Of<ILogger<SessionService>>());
        var deviceSvc = new Mock<IDeviceService>();

        var svc = new EncryptionService(
            db,
            sessionSvc,
            deviceSvc.Object,
            dra,
            Mock.Of<ILogger<EncryptionService>>(),
            new API.Services.Encryption.SessionLockManager());

        return (svc, db, serverId);
    }

    // Creates the first message of a new session.
    public static EncryptedEnvelope BuildPreKeyEnvelope(
        Guid senderId, int senderDeviceId,
        Guid recipientId, int recipientDeviceId,
        byte[] recipientSignedPreKeyPub, byte[] recipientSignedPreKeyPriv,
        string plaintext)
    {
        var dra = new DoubleRatchetService();
        var sharedSecret = RandomNumberGenerator.GetBytes(32);
        var senderState = dra.InitializeSender(sharedSecret, recipientSignedPreKeyPub);
        var (encState, encodedMsg) = dra.Encrypt(senderState, plaintext);

        var preKeyMsg = new PreKeyRatchetMessage
        {
            BaseKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)),
            Message = JsonSerializer.Deserialize<RatchetMessage>(
                Encoding.UTF8.GetString(Convert.FromBase64String(encodedMsg)),
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })!
        };
        var json = JsonSerializer.Serialize(preKeyMsg, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

        return new EncryptedEnvelope
        {
            SenderId = senderId,
            SenderDeviceId = senderDeviceId,
            RecipientId = recipientId,
            RecipientDeviceId = recipientDeviceId,
            MessageType = 1, // First message
            Ciphertext = Convert.ToBase64String(Encoding.UTF8.GetBytes(json)),
            Timestamp = DateTimeOffset.UtcNow
        };
    }
}

public class EncryptionServiceMultiRoundTests
{
    [Fact]
    public async Task DecryptAsync_NormalMessages_ChainAdvancesAcrossMultipleRounds()
    {
        var (svc, db, _) = EncryptionServiceTestHarness.Create(Guid.NewGuid().ToString());
        var dra = new DoubleRatchetService();
        var senderId = Guid.NewGuid();
        var senderDeviceId = 10;
        var recipientDeviceId = 1;
        var sharedSecret = RandomNumberGenerator.GetBytes(32);

        var (receiverState, ratchetPub) = dra.InitializeReceiver(sharedSecret);
        var senderState = dra.InitializeSender(sharedSecret, ratchetPub);

        var sessionService = new SessionService(db, Mock.Of<ILogger<SessionService>>());
        var serverDeviceGuid = db.Devices.First().Id;
        await sessionService.StoreSessionAsync(
            serverDeviceGuid, senderId, senderDeviceId,
            JsonSerializer.Serialize(receiverState, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));

        for (var i = 1; i <= 5; i++)
        {
            var plaintext = $"Round {i} message";
            (senderState, var encoded) = dra.Encrypt(senderState, plaintext);

            var envelope = new EncryptedEnvelope
            {
                SenderId = senderId,
                SenderDeviceId = senderDeviceId,
                RecipientId = Guid.NewGuid(),
                RecipientDeviceId = recipientDeviceId,
                MessageType = 2, // Normal message
                Ciphertext = encoded,
                Timestamp = DateTimeOffset.UtcNow
            };

            var result = await svc.DecryptAsync(envelope);
            Assert.Equal(plaintext, result);
        }
    }

    [Fact]
    public async Task DecryptAsync_OutOfOrderMessages_AllDecryptedCorrectly()
    {
        var (svc, db, _) = EncryptionServiceTestHarness.Create(Guid.NewGuid().ToString());
        var dra = new DoubleRatchetService();
        var senderId = Guid.NewGuid();
        var senderDeviceId = 20;
        var recipientDeviceId = 1;
        var sharedSecret = RandomNumberGenerator.GetBytes(32);

        var (receiverState, ratchetPub) = dra.InitializeReceiver(sharedSecret);
        var senderState = dra.InitializeSender(sharedSecret, ratchetPub);

        var sessionService = new SessionService(db, Mock.Of<ILogger<SessionService>>());
        var serverDeviceGuid = db.Devices.First().Id;
        await sessionService.StoreSessionAsync(
            serverDeviceGuid, senderId, senderDeviceId,
            JsonSerializer.Serialize(receiverState, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));

        (senderState, var enc1) = dra.Encrypt(senderState, "Message 1");
        (senderState, var enc2) = dra.Encrypt(senderState, "Message 2");
        (_, var enc3) = dra.Encrypt(senderState, "Message 3");

        EncryptedEnvelope MakeEnvelope(string enc) => new()
        {
            SenderId = senderId,
            SenderDeviceId = senderDeviceId,
            RecipientId = Guid.NewGuid(),
            RecipientDeviceId = recipientDeviceId,
            MessageType = 2,
            Ciphertext = enc,
            Timestamp = DateTimeOffset.UtcNow
        };

        // Order 3, 1, 2
        var result3 = await svc.DecryptAsync(MakeEnvelope(enc3));
        var result1 = await svc.DecryptAsync(MakeEnvelope(enc1));
        var result2 = await svc.DecryptAsync(MakeEnvelope(enc2));

        Assert.Equal("Message 3", result3);
        Assert.Equal("Message 1", result1);
        Assert.Equal("Message 2", result2);
    }

    [Fact]
    public async Task DecryptAsync_TamperedNormalMessage_ReturnsNullWithoutThrowing()
    {
        var (svc, db, _) = EncryptionServiceTestHarness.Create(Guid.NewGuid().ToString());
        var dra = new DoubleRatchetService();
        var senderId = Guid.NewGuid();
        var senderDeviceId = 30;
        var sharedSecret = RandomNumberGenerator.GetBytes(32);

        var (receiverState, ratchetPub) = dra.InitializeReceiver(sharedSecret);
        var senderState = dra.InitializeSender(sharedSecret, ratchetPub);

        var sessionService = new SessionService(db, Mock.Of<ILogger<SessionService>>());
        await sessionService.StoreSessionAsync(
            db.Devices.First().Id, senderId, senderDeviceId,
            JsonSerializer.Serialize(receiverState, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));

        (_, var enc) = dra.Encrypt(senderState, "legitimate payload");

        // Changes every byte of the encrypted text.
        var msgJson = Encoding.UTF8.GetString(Convert.FromBase64String(enc));
        var msgDoc = JsonSerializer.Deserialize<JsonElement>(msgJson);
        var ct = Convert.FromBase64String(msgDoc.GetProperty("ciphertext").GetString()!);
        for (var i = 0; i < ct.Length; i++) ct[i] ^= 0xFF;

        using var buf = new System.IO.MemoryStream();
        using var writer = new Utf8JsonWriter(buf);
        writer.WriteStartObject();
        foreach (var prop in msgDoc.EnumerateObject())
        {
            if (prop.Name == "ciphertext")
                writer.WriteString("ciphertext", Convert.ToBase64String(ct));
            else
                prop.WriteTo(writer);
        }
        writer.WriteEndObject();
        writer.Flush();
        var tamperedEncoded = Convert.ToBase64String(buf.ToArray());

        var envelope = new EncryptedEnvelope
        {
            SenderId = senderId,
            SenderDeviceId = senderDeviceId,
            RecipientId = Guid.NewGuid(),
            RecipientDeviceId = 1,
            MessageType = 2,
            Ciphertext = tamperedEncoded,
            Timestamp = DateTimeOffset.UtcNow
        };

        // Returns null and does not throw
        var result = await svc.DecryptAsync(envelope);

        Assert.Null(result);
    }

    [Fact]
    public async Task DecryptAsync_GarbageCiphertext_ReturnsNullWithoutThrowing()
    {
        var (svc, db, _) = EncryptionServiceTestHarness.Create(Guid.NewGuid().ToString());
        var senderId = Guid.NewGuid();

        var dra = new DoubleRatchetService();
        var sharedSecret = RandomNumberGenerator.GetBytes(32);
        var (receiverState, _) = dra.InitializeReceiver(sharedSecret);

        var sessionService = new SessionService(db, Mock.Of<ILogger<SessionService>>());
        await sessionService.StoreSessionAsync(
            db.Devices.First().Id, senderId, 40,
            JsonSerializer.Serialize(receiverState, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));

        var envelope = new EncryptedEnvelope
        {
            SenderId = senderId,
            SenderDeviceId = 40,
            RecipientId = Guid.NewGuid(),
            RecipientDeviceId = 1,
            MessageType = 2,
            // Not a valid message
            Ciphertext = Convert.ToBase64String(RandomNumberGenerator.GetBytes(128)),
            Timestamp = DateTimeOffset.UtcNow
        };

        var result = await svc.DecryptAsync(envelope);
        Assert.Null(result);
    }
}
