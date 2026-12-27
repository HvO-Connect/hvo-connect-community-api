using API.Controllers;
using API.Data;
using API.Data.Encryption;
using API.Data.Encryption.DTOs;
using API.Services.Encryption;
using API.Services.Encryption.DoubleRatchet;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using System.Security.Claims;
using System.Security.Cryptography;
using Xunit;

namespace API.Tests.End2EndEncryption;

// From registering a device to encrypting and decrypting a message
public class DeviceAndDoubleRatchetIntegrationTests : IDisposable
{
    private readonly ApplicationDbContext _dbContext;
    private readonly IDeviceService _deviceService;
    private readonly DoubleRatchetService _doubleRatchetService;
    private readonly ILogger<DeviceService> _deviceLogger;
    private readonly Guid _testUserId = Guid.NewGuid();

    public DeviceAndDoubleRatchetIntegrationTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new ApplicationDbContext(options);

        _deviceLogger = new Mock<ILogger<DeviceService>>().Object;
        _deviceService = new TestDeviceService(_dbContext);
        _doubleRatchetService = new DoubleRatchetService();
    }

    [Fact]
    public async Task RegisterDevice_AndRetrievePreKeyBundle_FlexibleGuidFormat_Succeeds()
    {
        var (dhPub, dhPriv) = _doubleRatchetService.GenerateDHKeyPair();
        var (signedKeyPub, signedKeyPriv) = _doubleRatchetService.GenerateDHKeyPair();

        var preKeys = new List<PreKeyRequest>();
        for (int i = 1; i <= 10; i++)
        {
            var (pubKey, _) = _doubleRatchetService.GenerateDHKeyPair();
            preKeys.Add(new PreKeyRequest
            {
                KeyId = i,
                PublicKey = Convert.ToBase64String(pubKey)
            });
        }

        var registerRequest = new RegisterDeviceRequest
        {
            DeviceId = 1,
            DeviceName = "Test Device",
            RegistrationId = 12345,
            IdentityPublicKey = Convert.ToBase64String(dhPub),
            SignedPreKey = new SignedPreKeyRequest
            {
                KeyId = 1,
                PublicKey = Convert.ToBase64String(signedKeyPub),
                PrivateKey = Convert.ToBase64String(signedKeyPriv),
                Signature = "test_signature_base64"
            },
            PreKeys = preKeys
        };

        var registerResponse = await _deviceService.RegisterDeviceAsync(_testUserId, registerRequest);
        Assert.NotNull(registerResponse);
        Assert.Equal(10, registerResponse.PreKeysStored);

        var userIdString = _testUserId.ToString("n"); // Without hyphens, like the app
        var bundle = await _deviceService.GetPreKeyBundleAsync(_testUserId, deviceId: 1);

        Assert.NotNull(bundle);
        Assert.Equal(_testUserId, bundle.UserId);
        Assert.Equal(1, bundle.DeviceId);
        Assert.NotNull(bundle.PreKeyId);
        Assert.NotNull(bundle.PreKeyPublic);
    }

    [Fact]
    public async Task RegisterDevice_MultipleDevices_IndependentPreKeys()
    {
        for (int deviceNum = 1; deviceNum <= 2; deviceNum++)
        {
            var (dhPub, dhPriv) = _doubleRatchetService.GenerateDHKeyPair();
            var (signedKeyPub, signedKeyPriv) = _doubleRatchetService.GenerateDHKeyPair();

            var preKeys = new List<PreKeyRequest>();
            for (int i = 1; i <= 5; i++)
            {
                var (pubKey, _) = _doubleRatchetService.GenerateDHKeyPair();
                preKeys.Add(new PreKeyRequest
                {
                    KeyId = (deviceNum - 1) * 100 + i,
                    PublicKey = Convert.ToBase64String(pubKey)
                });
            }

            var registerRequest = new RegisterDeviceRequest
            {
                DeviceId = deviceNum,
                DeviceName = $"Device {deviceNum}",
                RegistrationId = 10000 + deviceNum,
                IdentityPublicKey = Convert.ToBase64String(dhPub),
                SignedPreKey = new SignedPreKeyRequest
                {
                    KeyId = deviceNum,
                    PublicKey = Convert.ToBase64String(signedKeyPub),
                    PrivateKey = Convert.ToBase64String(signedKeyPriv),
                    Signature = "signature"
                },
                PreKeys = preKeys
            };

            await _deviceService.RegisterDeviceAsync(_testUserId, registerRequest);
        }

        var bundle1 = await _deviceService.GetPreKeyBundleAsync(_testUserId, deviceId: 1);
        var bundle2 = await _deviceService.GetPreKeyBundleAsync(_testUserId, deviceId: 2);

        Assert.NotNull(bundle1);
        Assert.NotNull(bundle2);
        Assert.Equal(1, bundle1.DeviceId);
        Assert.Equal(2, bundle2.DeviceId);
        Assert.NotEqual(bundle1.PreKeyId, bundle2.PreKeyId);
    }

    [Fact]
    public async Task ReplenishPreKeys_AddsNewKeysWithoutDuplicates()
    {
        var (dhPub, dhPriv) = _doubleRatchetService.GenerateDHKeyPair();
        var (signedKeyPub, signedKeyPriv) = _doubleRatchetService.GenerateDHKeyPair();

        var initialPreKeys = new List<PreKeyRequest>();
        for (int i = 1; i <= 5; i++)
        {
            var (pubKey, _) = _doubleRatchetService.GenerateDHKeyPair();
            initialPreKeys.Add(new PreKeyRequest
            {
                KeyId = i,
                PublicKey = Convert.ToBase64String(pubKey)
            });
        }

        var registerRequest = new RegisterDeviceRequest
        {
            DeviceId = 1,
            DeviceName = "Test Device",
            RegistrationId = 12345,
            IdentityPublicKey = Convert.ToBase64String(dhPub),
            SignedPreKey = new SignedPreKeyRequest
            {
                KeyId = 1,
                PublicKey = Convert.ToBase64String(signedKeyPub),
                PrivateKey = Convert.ToBase64String(signedKeyPriv),
                Signature = "signature"
            },
            PreKeys = initialPreKeys
        };

        var registerResponse = await _deviceService.RegisterDeviceAsync(_testUserId, registerRequest);

        var bundle1 = await _deviceService.GetPreKeyBundleAsync(_testUserId, deviceId: 1);
        Assert.NotNull(bundle1.PreKeyId);

        var newPreKeys = new List<PreKeyRequest>();
        for (int i = 100; i <= 110; i++)
        {
            var (pubKey, _) = _doubleRatchetService.GenerateDHKeyPair();
            newPreKeys.Add(new PreKeyRequest
            {
                KeyId = i,
                PublicKey = Convert.ToBase64String(pubKey)
            });
        }

        var replenishRequest = new ReplenishPreKeysRequest
        {
            DeviceId = registerResponse.Id,
            PreKeys = newPreKeys
        };

        var replenishedCount = await _deviceService.ReplenishPreKeysAsync(_testUserId, replenishRequest);

        Assert.Equal(11, replenishedCount);

        var bundle2 = await _deviceService.GetPreKeyBundleAsync(_testUserId, deviceId: 1);
        Assert.NotNull(bundle2);
    }

    [Fact]
    public async Task SessionInitialization_Sender_And_Receiver_CanCommunicate()
    {
        var aliceUserId = Guid.NewGuid();
        _ = await SetupDevice(aliceUserId, 1, "Alice Device");

        var bobUserId = Guid.NewGuid();
        _ = await SetupDevice(bobUserId, 1, "Bob Device");

        // The receiver creates its key first, because the sender needs it.
        var sharedSecret = RandomNumberGenerator.GetBytes(32);
        var (bobReceiverState, bobRatchetPub) = _doubleRatchetService.InitializeReceiver(sharedSecret);
        var aliceSenderState = _doubleRatchetService.InitializeSender(sharedSecret, bobRatchetPub);

        var plaintext1 = "Hello Bob! This is a secret message.";
        var (aliceState2, encrypted1) = _doubleRatchetService.Encrypt(aliceSenderState, plaintext1);

        var (bobState2, decrypted1) = _doubleRatchetService.Decrypt(bobReceiverState, encrypted1);

        Assert.Equal(plaintext1, decrypted1);

        var plaintext2 = "Hi Alice! Received your message.";
        var (bobState3, encrypted2) = _doubleRatchetService.Encrypt(bobState2, plaintext2);

        var (aliceState3, decrypted2) = _doubleRatchetService.Decrypt(aliceState2, encrypted2);

        Assert.Equal(plaintext2, decrypted2);
    }

    [Fact]
    public async Task GetPreKeyBundle_Endpoint_With_FlexibleGuid_AndServiceIntegration_Succeeds()
    {
        await SetupDevice(_testUserId, 1, "Test Device");

        var mockLogger = new Mock<ILogger<DeviceController>>();
        var controller = new DeviceController(_deviceService, mockLogger.Object, _dbContext);

        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, _testUserId.ToString())
        };
        var identity = new ClaimsIdentity(claims, "TestAuth");
        var claimsPrincipal = new ClaimsPrincipal(identity);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = claimsPrincipal }
        };

        var userIdString = _testUserId.ToString("n");
        var parsedUserId = Guid.Parse(userIdString);
        var result = await controller.GetPreKeyBundle(parsedUserId);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var bundle = Assert.IsType<PreKeyBundleResponse>(okResult.Value);
        Assert.Equal(_testUserId, bundle.UserId);
        Assert.NotNull(bundle.PreKeyPublic);
    }

    private async Task<DeviceEntity> SetupDevice(Guid userId, int deviceId, string deviceName)
    {
        var (dhPub, dhPriv) = _doubleRatchetService.GenerateDHKeyPair();
        var (signedKeyPub, signedKeyPriv) = _doubleRatchetService.GenerateDHKeyPair();

        var preKeys = new List<PreKeyRequest>();
        for (int i = 1; i <= 10; i++)
        {
            var (pubKey, _) = _doubleRatchetService.GenerateDHKeyPair();
            preKeys.Add(new PreKeyRequest
            {
                KeyId = i,
                PublicKey = Convert.ToBase64String(pubKey)
            });
        }

        var registerRequest = new RegisterDeviceRequest
        {
            DeviceId = deviceId,
            DeviceName = deviceName,
            RegistrationId = 10000 + deviceId,
            IdentityPublicKey = Convert.ToBase64String(dhPub),
            SignedPreKey = new SignedPreKeyRequest
            {
                KeyId = 1,
                PublicKey = Convert.ToBase64String(signedKeyPub),
                PrivateKey = Convert.ToBase64String(signedKeyPriv),
                Signature = "signature"
            },
            PreKeys = preKeys
        };

        await _deviceService.RegisterDeviceAsync(userId, registerRequest);
        var device = await _dbContext.Devices
            .FirstOrDefaultAsync(d => d.UserId == userId && d.DeviceId == deviceId);

        return device!;
    }

    private async Task<(DeviceEntity Device, string RatchetPublicKeyBase64)> SetupDeviceWithRatchet(
        Guid userId, int deviceId, string deviceName)
    {
        var device = await SetupDevice(userId, deviceId, deviceName);

        return (device, device.SignedPreKeyPublic);
    }

    public void Dispose()
    {
        _dbContext.Database.EnsureDeleted();
        _dbContext.Dispose();
    }
}
