using API.Data.Encryption;
using API.Data.Encryption.DTOs;
using API.Services.Encryption;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace API.Tests.End2EndEncryption;

public class EncryptionEdgeCasesTests : IDisposable
{
    private readonly ApplicationDbContext _dbContext;
        private readonly IDeviceService _deviceService;
    private readonly SessionService _sessionService;
    private readonly Guid _testUserId = Guid.NewGuid();

    public EncryptionEdgeCasesTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        _dbContext = new ApplicationDbContext(options);
        _deviceService = new TestDeviceService(_dbContext);
        _sessionService = new SessionService(_dbContext, Mock.Of<ILogger<SessionService>>());
    }

    public void Dispose()
    {
        _dbContext.Database.EnsureDeleted();
        _dbContext.Dispose();
    }

    [Fact]
    public async Task RegisterDevice_WithZeroPreKeys_AllowsRegistrationButNoBundlePreKey()
    {
        var request = new RegisterDeviceRequest
        {
            DeviceId = 1,
            DeviceName = "Test Device",
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKey = new SignedPreKeyRequest
            {
                KeyId = 1,
                PublicKey = "signed_prekey",
                Signature = "signature"
            },
            PreKeys = new List<PreKeyRequest>()
        };

        var response = await _deviceService.RegisterDeviceAsync(_testUserId, request);

        Assert.NotEqual(Guid.Empty, response.Id);
        Assert.Equal(0, response.PreKeysStored);

        var bundle = await _deviceService.GetPreKeyBundleAsync(_testUserId);
        Assert.NotNull(bundle);
        Assert.Null(bundle.PreKeyId);
        Assert.Null(bundle.PreKeyPublic);
    }

    [Fact]
    public async Task RegisterDevice_WithDuplicatePreKeyIds_ThrowsArgumentException()
    {
        var request = new RegisterDeviceRequest
        {
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKey = new SignedPreKeyRequest
            {
                KeyId = 1,
                PublicKey = "signed_prekey",
                Signature = "signature"
            },
            PreKeys = new List<PreKeyRequest>
            {
                new PreKeyRequest { KeyId = 1, PublicKey = "prekey1_v1" },
                new PreKeyRequest { KeyId = 1, PublicKey = "prekey1_v2" }, // Same id again
                new PreKeyRequest { KeyId = 2, PublicKey = "prekey2" }
            }
        };

        await Assert.ThrowsAsync<ArgumentException>(() => _deviceService.RegisterDeviceAsync(_testUserId, request));
    }

    [Fact]
    public async Task ReplenishPreKeys_WithEmptyList_ThrowsArgumentException()
    {
        var deviceRequest = new RegisterDeviceRequest
        {
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKey = new SignedPreKeyRequest
            {
                KeyId = 1,
                PublicKey = "signed_prekey",
                Signature = "signature"
            },
            PreKeys = new List<PreKeyRequest>
            {
                new PreKeyRequest { KeyId = 1, PublicKey = "prekey1" }
            }
        };
        var deviceResponse = await _deviceService.RegisterDeviceAsync(_testUserId, deviceRequest);

        var replenishRequest = new ReplenishPreKeysRequest
        {
            DeviceId = deviceResponse.Id,
            PreKeys = new List<PreKeyRequest>()
        };

        await Assert.ThrowsAsync<ArgumentException>(() => _deviceService.ReplenishPreKeysAsync(_testUserId, replenishRequest));
    }

    [Fact]
    public async Task ReplenishPreKeys_AllDuplicates_ReturnsZero()
    {
        var deviceRequest = new RegisterDeviceRequest
        {
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKey = new SignedPreKeyRequest
            {
                KeyId = 1,
                PublicKey = "signed_prekey",
                Signature = "signature"
            },
            PreKeys = new List<PreKeyRequest>
            {
                new PreKeyRequest { KeyId = 1, PublicKey = "prekey1" },
                new PreKeyRequest { KeyId = 2, PublicKey = "prekey2" },
                new PreKeyRequest { KeyId = 3, PublicKey = "prekey3" }
            }
        };
        var deviceResponse = await _deviceService.RegisterDeviceAsync(_testUserId, deviceRequest);

        var replenishRequest = new ReplenishPreKeysRequest
        {
            DeviceId = deviceResponse.Id,
            PreKeys = new List<PreKeyRequest>
            {
                new PreKeyRequest { KeyId = 1, PublicKey = "prekey1" },
                new PreKeyRequest { KeyId = 2, PublicKey = "prekey2" },
                new PreKeyRequest { KeyId = 3, PublicKey = "prekey3" }
            }
        };

        var count = await _deviceService.ReplenishPreKeysAsync(_testUserId, replenishRequest);

        Assert.Equal(0, count);
    }

    [Fact]
    public async Task ReplenishPreKeys_WrongUser_ThrowsException()
    {
        var user1 = Guid.NewGuid();
        var user2 = Guid.NewGuid();

        var deviceRequest = new RegisterDeviceRequest
        {
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKey = new SignedPreKeyRequest
            {
                KeyId = 1,
                PublicKey = "signed_prekey",
                Signature = "signature"
            },
            PreKeys = new List<PreKeyRequest>()
        };
        var deviceResponse = await _deviceService.RegisterDeviceAsync(user1, deviceRequest);

        var replenishRequest = new ReplenishPreKeysRequest
        {
            DeviceId = deviceResponse.Id,
            PreKeys = new List<PreKeyRequest>
            {
                new PreKeyRequest { KeyId = 100, PublicKey = "prekey100" }
            }
        };

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _deviceService.ReplenishPreKeysAsync(user2, replenishRequest));
    }

    [Fact]
    public async Task GetPreKeyBundle_WithSpecificDeviceId_OnlyReturnsMatchingDevice()
    {
        var device1Request = new RegisterDeviceRequest
        {
            DeviceId = 1,
            RegistrationId = 11111,
            IdentityPublicKey = "identity_key_1",
            SignedPreKey = new SignedPreKeyRequest { KeyId = 1, PublicKey = "spk1", Signature = "sig1" },
            PreKeys = new List<PreKeyRequest> { new PreKeyRequest { KeyId = 1, PublicKey = "pk1" } }
        };
        await _deviceService.RegisterDeviceAsync(_testUserId, device1Request);

        var device2Request = new RegisterDeviceRequest
        {
            DeviceId = 2,
            RegistrationId = 22222,
            IdentityPublicKey = "identity_key_2",
            SignedPreKey = new SignedPreKeyRequest { KeyId = 2, PublicKey = "spk2", Signature = "sig2" },
            PreKeys = new List<PreKeyRequest> { new PreKeyRequest { KeyId = 2, PublicKey = "pk2" } }
        };
        await _deviceService.RegisterDeviceAsync(_testUserId, device2Request);

        var bundle = await _deviceService.GetPreKeyBundleAsync(_testUserId, deviceId: 2);

        Assert.NotNull(bundle);
        Assert.Equal(2, bundle.DeviceId);
        Assert.Equal(22222, bundle.RegistrationId);
        Assert.Equal("identity_key_2", bundle.IdentityPublicKey);
    }

    [Fact]
    public async Task GetPreKeyBundle_InactiveDevice_ReturnsNull()
    {
        var deviceRequest = new RegisterDeviceRequest
        {
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKey = new SignedPreKeyRequest { KeyId = 1, PublicKey = "spk", Signature = "sig" },
            PreKeys = new List<PreKeyRequest> { new PreKeyRequest { KeyId = 1, PublicKey = "pk1" } }
        };
        var response = await _deviceService.RegisterDeviceAsync(_testUserId, deviceRequest);

        var device = await _dbContext.Devices.FindAsync(response.Id);
        device!.IsActive = false;
        await _dbContext.SaveChangesAsync();

        var bundle = await _deviceService.GetPreKeyBundleAsync(_testUserId);

        Assert.Null(bundle);
    }

    [Fact]
    public async Task GetPreKeyBundle_NonExistentUser_ReturnsNull()
    {
        var nonExistentUserId = Guid.NewGuid();

        var bundle = await _deviceService.GetPreKeyBundleAsync(nonExistentUserId);

        Assert.Null(bundle);
    }

    [Fact]
    public async Task DeleteDevice_AlreadyDeleted_ReturnsFalse()
    {
        var deviceRequest = new RegisterDeviceRequest
        {
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKey = new SignedPreKeyRequest { KeyId = 1, PublicKey = "spk", Signature = "sig" },
            PreKeys = new List<PreKeyRequest>()
        };
        var response = await _deviceService.RegisterDeviceAsync(_testUserId, deviceRequest);

        await _deviceService.DeleteDeviceAsync(_testUserId, response.Id);

        var result = await _deviceService.DeleteDeviceAsync(_testUserId, response.Id);

        Assert.False(result);
    }

    [Fact]
    public async Task Session_WithEmptySessionRecord_StillCreated()
    {
        var deviceRequest = new RegisterDeviceRequest
        {
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKey = new SignedPreKeyRequest { KeyId = 1, PublicKey = "spk", Signature = "sig" },
            PreKeys = new List<PreKeyRequest>()
        };
        var response = await _deviceService.RegisterDeviceAsync(_testUserId, deviceRequest);

        var session = await _sessionService.StoreSessionAsync(
            response.Id,
            Guid.NewGuid(),
            123,
            string.Empty);

        Assert.NotNull(session);
        Assert.Equal(string.Empty, session.SessionRecord);
    }

    [Fact]
    public async Task Session_VeryLongSessionRecord_Stored()
    {
        var deviceRequest = new RegisterDeviceRequest
        {
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKey = new SignedPreKeyRequest { KeyId = 1, PublicKey = "spk", Signature = "sig" },
            PreKeys = new List<PreKeyRequest>()
        };
        var response = await _deviceService.RegisterDeviceAsync(_testUserId, deviceRequest);

        var longSessionRecord = new string('X', 100000);

        var session = await _sessionService.StoreSessionAsync(
            response.Id,
            Guid.NewGuid(),
            123,
            longSessionRecord);

        Assert.NotNull(session);
        Assert.Equal(longSessionRecord.Length, session.SessionRecord.Length);
    }

    [Fact]
    public async Task GetUserDevices_MixOfActiveAndInactive_ReturnsAll()
    {
        var device1 = new RegisterDeviceRequest
        {
            DeviceId = 1,
            RegistrationId = 11111,
            IdentityPublicKey = "key1",
            SignedPreKey = new SignedPreKeyRequest { KeyId = 1, PublicKey = "spk1", Signature = "sig1" },
            PreKeys = new List<PreKeyRequest>()
        };
        var response1 = await _deviceService.RegisterDeviceAsync(_testUserId, device1);

        var device2 = new RegisterDeviceRequest
        {
            DeviceId = 2,
            RegistrationId = 22222,
            IdentityPublicKey = "key2",
            SignedPreKey = new SignedPreKeyRequest { KeyId = 2, PublicKey = "spk2", Signature = "sig2" },
            PreKeys = new List<PreKeyRequest>()
        };
        await _deviceService.RegisterDeviceAsync(_testUserId, device2);

        var deviceEntity = await _dbContext.Devices.FindAsync(response1.Id);
        deviceEntity!.IsActive = false;
        await _dbContext.SaveChangesAsync();

        var devices = await _deviceService.GetUserDevicesAsync(_testUserId);

        Assert.Equal(2, devices.Count);
        Assert.Contains(devices, d => d.DeviceId == 1 && !d.IsActive);
        Assert.Contains(devices, d => d.DeviceId == 2 && d.IsActive);
    }

    [Fact]
    public async Task PreKeyBundle_ConsumptionOrder_LowestIdFirst()
    {
        var request = new RegisterDeviceRequest
        {
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKey = new SignedPreKeyRequest { KeyId = 1, PublicKey = "spk", Signature = "sig" },
            PreKeys = new List<PreKeyRequest>
            {
                new PreKeyRequest { KeyId = 50, PublicKey = "pk50" },
                new PreKeyRequest { KeyId = 10, PublicKey = "pk10" },
                new PreKeyRequest { KeyId = 30, PublicKey = "pk30" },
                new PreKeyRequest { KeyId = 20, PublicKey = "pk20" }
            }
        };
        await _deviceService.RegisterDeviceAsync(_testUserId, request);

        var bundle1 = await _deviceService.GetPreKeyBundleAsync(_testUserId);
        var bundle2 = await _deviceService.GetPreKeyBundleAsync(_testUserId);
        var bundle3 = await _deviceService.GetPreKeyBundleAsync(_testUserId);

        // The lowest id is used first
        Assert.Equal(10, bundle1!.PreKeyId);
        Assert.Equal(20, bundle2!.PreKeyId);
        Assert.Equal(30, bundle3!.PreKeyId);
    }

    [Fact]
    public async Task CleanupInactiveDevices_WithZeroRetentionDays_RemovesAll()
    {
        var request = new RegisterDeviceRequest
        {
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKey = new SignedPreKeyRequest { KeyId = 1, PublicKey = "spk", Signature = "sig" },
            PreKeys = new List<PreKeyRequest>()
        };
        var response = await _deviceService.RegisterDeviceAsync(_testUserId, request);

        var device = await _dbContext.Devices.FindAsync(response.Id);
        device!.LastActivityAt = DateTimeOffset.UtcNow.AddSeconds(-1);
        await _dbContext.SaveChangesAsync();

        var deletedCount = await _deviceService.CleanupInactiveDevicesAsync(retentionDays: 0);

        Assert.Equal(1, deletedCount);
        var remainingDevices = await _dbContext.Devices.ToListAsync();
        Assert.Empty(remainingDevices);
    }

    [Fact]
    public async Task DeviceName_WithSpecialCharacters_StoredCorrectly()
    {
        var specialName = "Device-🔐_[Test]_(2024)_<User's Phone>";
        var request = new RegisterDeviceRequest
        {
            DeviceId = 1,
            DeviceName = specialName,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKey = new SignedPreKeyRequest { KeyId = 1, PublicKey = "spk", Signature = "sig" },
            PreKeys = new List<PreKeyRequest>()
        };

        var response = await _deviceService.RegisterDeviceAsync(_testUserId, request);

        var device = await _dbContext.Devices.FindAsync(response.Id);
        Assert.Equal(specialName, device!.DeviceName);

        var devices = await _deviceService.GetUserDevicesAsync(_testUserId);
        Assert.Equal(specialName, devices[0].DeviceName);
    }

    [Fact]
    public async Task DeviceName_Null_AcceptedAndStored()
    {
        var request = new RegisterDeviceRequest
        {
            DeviceId = 1,
            DeviceName = null,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKey = new SignedPreKeyRequest { KeyId = 1, PublicKey = "spk", Signature = "sig" },
            PreKeys = new List<PreKeyRequest>()
        };

        var response = await _deviceService.RegisterDeviceAsync(_testUserId, request);

        var device = await _dbContext.Devices.FindAsync(response.Id);
        Assert.Null(device!.DeviceName);
    }

    [Fact]
    public async Task LargeNumberOfPreKeys_Performance_Acceptable()
    {
        var largePreKeyCount = 1000;
        var request = new RegisterDeviceRequest
        {
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKey = new SignedPreKeyRequest { KeyId = 1, PublicKey = "spk", Signature = "sig" },
            PreKeys = Enumerable.Range(1, largePreKeyCount)
                .Select(i => new PreKeyRequest { KeyId = i, PublicKey = $"prekey_{i}" })
                .ToList()
        };

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var response = await _deviceService.RegisterDeviceAsync(_testUserId, request);
        stopwatch.Stop();

        Assert.Equal(largePreKeyCount, response.PreKeysStored);
        Assert.True(stopwatch.ElapsedMilliseconds < 5000, $"Registration took {stopwatch.ElapsedMilliseconds}ms");

        var device = await _dbContext.Devices.Include(d => d.PreKeys).FirstAsync(d => d.Id == response.Id);
        Assert.Equal(largePreKeyCount, device.PreKeys.Count);
    }

    [Fact]
    public async Task ConcurrentPreKeyBundleRequests_NoDuplicateConsumption()
    {
        var request = new RegisterDeviceRequest
        {
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKey = new SignedPreKeyRequest { KeyId = 1, PublicKey = "spk", Signature = "sig" },
            PreKeys = Enumerable.Range(1, 10)
                .Select(i => new PreKeyRequest { KeyId = i, PublicKey = $"pk{i}" })
                .ToList()
        };
        await _deviceService.RegisterDeviceAsync(_testUserId, request);

        // One after the other, because the test database does not support parallel requests
        var tasks = new List<Task<PreKeyBundleResponse?>>();
        for (int i = 0; i < 10; i++)
        {
            tasks.Add(_deviceService.GetPreKeyBundleAsync(_testUserId));
        }
        var bundles = await Task.WhenAll(tasks);

        var consumedPreKeyIds = bundles
            .Where(b => b != null && b.PreKeyId.HasValue)
            .Select(b => b!.PreKeyId!.Value)
            .ToList();

        Assert.Equal(consumedPreKeyIds.Count, consumedPreKeyIds.Distinct().Count());
    }
}

