using API.Data.Encryption;
using API.Data.Encryption.DTOs;
using API.Services.Encryption;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace API.Tests.End2EndEncryption;

public class DeviceServiceTests : IDisposable
{
    private readonly ApplicationDbContext _dbContext;
    private readonly Mock<ILogger<DeviceService>> _mockLogger;
    private readonly IDeviceService _deviceService;
    private readonly Guid _testUserId = Guid.NewGuid();

    public DeviceServiceTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        _dbContext = new ApplicationDbContext(options);
        _mockLogger = new Mock<ILogger<DeviceService>>();
        _deviceService = new TestDeviceService(_dbContext);
    }

    public void Dispose()
    {
        _dbContext.Database.EnsureDeleted();
        _dbContext.Dispose();
    }

    [Fact]
    public async Task RegisterDeviceAsync_NewDevice_CreatesDeviceSuccessfully()
    {
        var request = new RegisterDeviceRequest
        {
            DeviceId = 1,
            DeviceName = "iPhone 15",
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key_base64_encoded_value",
            SignedPreKey = new SignedPreKeyRequest
            {
                KeyId = 1,
                PublicKey = "signed_prekey_public_base64",
                Signature = "signature_base64"
            },
            PreKeys = new List<PreKeyRequest>
            {
                new PreKeyRequest { KeyId = 1, PublicKey = "prekey1_public" },
                new PreKeyRequest { KeyId = 2, PublicKey = "prekey2_public" },
                new PreKeyRequest { KeyId = 3, PublicKey = "prekey3_public" }
            }
        };

        var response = await _deviceService.RegisterDeviceAsync(_testUserId, request);

        Assert.NotEqual(Guid.Empty, response.Id);
        Assert.Equal(request.DeviceId, response.DeviceId);
        Assert.Equal(3, response.PreKeysStored);
        Assert.True(response.RegisteredAt <= DateTimeOffset.UtcNow);

        var device = await _dbContext.Devices.Include(d => d.PreKeys).FirstOrDefaultAsync(d => d.Id == response.Id);
        Assert.NotNull(device);
        Assert.Equal(_testUserId, device.UserId);
        Assert.Equal(request.DeviceId, device.DeviceId);
        Assert.Equal(request.DeviceName, device.DeviceName);
        Assert.Equal(request.IdentityPublicKey, device.IdentityPublicKey);
        Assert.Equal(3, device.PreKeys.Count);
        Assert.True(device.IsActive);
    }

    [Fact]
    public async Task RegisterDeviceAsync_ExistingDevice_UpdatesDeviceAndReplacesPreKeys()
    {
        var deviceId = 1;
        var existingDevice = new DeviceEntity
        {
            Id = Guid.NewGuid(),
            UserId = _testUserId,
            DeviceId = deviceId,
            DeviceName = "Old Device Name",
            RegistrationId = 11111,
            IdentityPublicKey = "old_identity_key",
            SignedPreKeyId = 0,
            SignedPreKeyPublic = "old_signed_prekey",
            SignedPreKeySignature = "old_signature",
            SignedPreKeyCreatedAt = DateTimeOffset.UtcNow.AddDays(-10),
            LastActivityAt = DateTimeOffset.UtcNow.AddDays(-5),
            IsActive = false,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-30),
            UpdatedAt = DateTimeOffset.UtcNow.AddDays(-5)
        };

        _dbContext.Devices.Add(existingDevice);
        _dbContext.PreKeys.AddRange(new[]
        {
            new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = existingDevice.Id, PreKeyId = 10, PublicKey = "old_prekey1", IsUsed = false, UploadedAt = DateTimeOffset.UtcNow.AddDays(-10) },
            new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = existingDevice.Id, PreKeyId = 11, PublicKey = "old_prekey2", IsUsed = true, UploadedAt = DateTimeOffset.UtcNow.AddDays(-10), UsedAt = DateTimeOffset.UtcNow.AddDays(-8) }
        });
        await _dbContext.SaveChangesAsync();

        var request = new RegisterDeviceRequest
        {
            DeviceId = deviceId,
            DeviceName = "Updated Device Name",
            RegistrationId = 22222,
            IdentityPublicKey = "new_identity_key",
            SignedPreKey = new SignedPreKeyRequest
            {
                KeyId = 2,
                PublicKey = "new_signed_prekey_public",
                Signature = "new_signature"
            },
            PreKeys = new List<PreKeyRequest>
            {
                new PreKeyRequest { KeyId = 20, PublicKey = "new_prekey1" },
                new PreKeyRequest { KeyId = 21, PublicKey = "new_prekey2" }
            }
        };

        var response = await _deviceService.RegisterDeviceAsync(_testUserId, request);

        Assert.Equal(existingDevice.Id, response.Id);
        Assert.Equal(request.DeviceId, response.DeviceId);
        Assert.Equal(2, response.PreKeysStored);

        var updatedDevice = await _dbContext.Devices.Include(d => d.PreKeys).FirstOrDefaultAsync(d => d.Id == existingDevice.Id);
        Assert.NotNull(updatedDevice);
        Assert.Equal(request.DeviceName, updatedDevice.DeviceName);
        Assert.Equal(request.IdentityPublicKey, updatedDevice.IdentityPublicKey);
        Assert.Equal(request.RegistrationId, updatedDevice.RegistrationId);
        Assert.True(updatedDevice.IsActive);

        Assert.Equal(2, updatedDevice.PreKeys.Count);
        Assert.Contains(updatedDevice.PreKeys, pk => pk.PreKeyId == 20);
        Assert.Contains(updatedDevice.PreKeys, pk => pk.PreKeyId == 21);
        Assert.DoesNotContain(updatedDevice.PreKeys, pk => pk.PreKeyId == 10 || pk.PreKeyId == 11);
    }

    [Fact]
    public async Task DeleteDeviceAsync_ExistingDevice_DeletesDeviceAndRelatedData()
    {
        var device = new DeviceEntity
        {
            Id = Guid.NewGuid(),
            UserId = _testUserId,
            DeviceId = 1,
            DeviceName = "Test Device",
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKeyId = 1,
            SignedPreKeyPublic = "signed_prekey",
            SignedPreKeySignature = "signature",
            SignedPreKeyCreatedAt = DateTimeOffset.UtcNow,
            LastActivityAt = DateTimeOffset.UtcNow,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.Devices.Add(device);

        var preKeys = new[]
        {
            new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = device.Id, PreKeyId = 1, PublicKey = "prekey1", IsUsed = false, UploadedAt = DateTimeOffset.UtcNow },
            new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = device.Id, PreKeyId = 2, PublicKey = "prekey2", IsUsed = false, UploadedAt = DateTimeOffset.UtcNow }
        };
        _dbContext.PreKeys.AddRange(preKeys);

        var sessions = new[]
        {
            new SessionEntity { Id = Guid.NewGuid(), LocalDeviceId = device.Id, RemoteUserId = Guid.NewGuid(), RemoteDeviceId = 2, SessionRecord = "session_data", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow, Version = 1, IsActive = true, LastUsedAt = DateTimeOffset.UtcNow }
        };
        _dbContext.Sessions.AddRange(sessions);

        await _dbContext.SaveChangesAsync();

        var result = await _deviceService.DeleteDeviceAsync(_testUserId, device.Id);

        Assert.True(result);

        var deletedDevice = await _dbContext.Devices.FindAsync(device.Id);
        Assert.Null(deletedDevice);

        var remainingPreKeys = await _dbContext.PreKeys.Where(pk => pk.DeviceEntityId == device.Id).ToListAsync();
        Assert.Empty(remainingPreKeys);

        var remainingSessions = await _dbContext.Sessions.Where(s => s.LocalDeviceId == device.Id).ToListAsync();
        Assert.Empty(remainingSessions);
    }

    [Fact]
    public async Task DeleteDeviceAsync_NonExistentDevice_ReturnsFalse()
    {
        var nonExistentDeviceId = Guid.NewGuid();

        var result = await _deviceService.DeleteDeviceAsync(_testUserId, nonExistentDeviceId);

        Assert.False(result);
    }

    [Fact]
    public async Task DeleteDeviceAsync_DeviceOfDifferentUser_ReturnsFalse()
    {
        var otherUserId = Guid.NewGuid();
        var device = new DeviceEntity
        {
            Id = Guid.NewGuid(),
            UserId = otherUserId,
            DeviceId = 1,
            DeviceName = "Other User's Device",
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKeyId = 1,
            SignedPreKeyPublic = "signed_prekey",
            SignedPreKeySignature = "signature",
            SignedPreKeyCreatedAt = DateTimeOffset.UtcNow,
            LastActivityAt = DateTimeOffset.UtcNow,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.Devices.Add(device);
        await _dbContext.SaveChangesAsync();

        var result = await _deviceService.DeleteDeviceAsync(_testUserId, device.Id);

        Assert.False(result);

        var existingDevice = await _dbContext.Devices.FindAsync(device.Id);
        Assert.NotNull(existingDevice);
    }

    [Fact]
    public async Task GetUserDevicesAsync_ReturnsAllUserDevices()
    {
        var device1 = new DeviceEntity
        {
            Id = Guid.NewGuid(),
            UserId = _testUserId,
            DeviceId = 1,
            DeviceName = "Device 1",
            RegistrationId = 11111,
            IdentityPublicKey = "identity_key_1",
            SignedPreKeyId = 1,
            SignedPreKeyPublic = "signed_prekey_1",
            SignedPreKeySignature = "signature_1",
            SignedPreKeyCreatedAt = DateTimeOffset.UtcNow,
            LastActivityAt = DateTimeOffset.UtcNow,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-10),
            UpdatedAt = DateTimeOffset.UtcNow
        };

        var device2 = new DeviceEntity
        {
            Id = Guid.NewGuid(),
            UserId = _testUserId,
            DeviceId = 2,
            DeviceName = "Device 2",
            RegistrationId = 22222,
            IdentityPublicKey = "identity_key_2",
            SignedPreKeyId = 2,
            SignedPreKeyPublic = "signed_prekey_2",
            SignedPreKeySignature = "signature_2",
            SignedPreKeyCreatedAt = DateTimeOffset.UtcNow,
            LastActivityAt = DateTimeOffset.UtcNow.AddDays(-1),
            IsActive = false,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-20),
            UpdatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.Devices.AddRange(device1, device2);

        _dbContext.PreKeys.AddRange(
            new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = device1.Id, PreKeyId = 1, PublicKey = "pk1", IsUsed = false, UploadedAt = DateTimeOffset.UtcNow },
            new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = device1.Id, PreKeyId = 2, PublicKey = "pk2", IsUsed = false, UploadedAt = DateTimeOffset.UtcNow },
            new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = device1.Id, PreKeyId = 3, PublicKey = "pk3", IsUsed = true, UploadedAt = DateTimeOffset.UtcNow, UsedAt = DateTimeOffset.UtcNow }
        );

        await _dbContext.SaveChangesAsync();

        var devices = await _deviceService.GetUserDevicesAsync(_testUserId);

        Assert.Equal(2, devices.Count);

        var deviceSummary1 = devices.First(d => d.DeviceId == 1);
        Assert.Equal("Device 1", deviceSummary1.DeviceName);
        Assert.True(deviceSummary1.IsActive);
        Assert.Equal(2, deviceSummary1.AvailablePreKeys); // Only unused keys

        var deviceSummary2 = devices.First(d => d.DeviceId == 2);
        Assert.Equal("Device 2", deviceSummary2.DeviceName);
        Assert.False(deviceSummary2.IsActive);
        Assert.Equal(0, deviceSummary2.AvailablePreKeys);
    }

    [Fact]
    public async Task GetUserDevicesAsync_NoDevices_ReturnsEmptyList()
    {
        var devices = await _deviceService.GetUserDevicesAsync(_testUserId);

        Assert.Empty(devices);
    }

    [Fact]
    public async Task GetPreKeyBundleAsync_WithAvailablePreKey_ReturnsCompleteBundle()
    {
        var device = new DeviceEntity
        {
            Id = Guid.NewGuid(),
            UserId = _testUserId,
            DeviceId = 1,
            DeviceName = "Test Device",
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key_base64",
            SignedPreKeyId = 5,
            SignedPreKeyPublic = "signed_prekey_public_base64",
            SignedPreKeySignature = "signature_base64",
            SignedPreKeyCreatedAt = DateTimeOffset.UtcNow,
            LastActivityAt = DateTimeOffset.UtcNow,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.Devices.Add(device);

        var preKeys = new[]
        {
            new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = device.Id, PreKeyId = 10, PublicKey = "prekey10_public", IsUsed = false, UploadedAt = DateTimeOffset.UtcNow },
            new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = device.Id, PreKeyId = 11, PublicKey = "prekey11_public", IsUsed = false, UploadedAt = DateTimeOffset.UtcNow },
            new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = device.Id, PreKeyId = 12, PublicKey = "prekey12_public", IsUsed = true, UploadedAt = DateTimeOffset.UtcNow, UsedAt = DateTimeOffset.UtcNow }
        };
        _dbContext.PreKeys.AddRange(preKeys);

        await _dbContext.SaveChangesAsync();

        var bundle = await _deviceService.GetPreKeyBundleAsync(_testUserId);

        Assert.NotNull(bundle);
        Assert.Equal(_testUserId, bundle.UserId);
        Assert.Equal(device.DeviceId, bundle.DeviceId);
        Assert.Equal(device.RegistrationId, bundle.RegistrationId);
        Assert.Equal(device.IdentityPublicKey, bundle.IdentityPublicKey);
        Assert.Equal(device.SignedPreKeyId, bundle.SignedPreKeyId);
        Assert.Equal(device.SignedPreKeyPublic, bundle.SignedPreKeyPublic);
        Assert.Equal(device.SignedPreKeySignature, bundle.SignedPreKeySignature);
        Assert.NotNull(bundle.PreKeyId);
        Assert.NotNull(bundle.PreKeyPublic);
        Assert.Equal(10, bundle.PreKeyId); // Lowest id

        var usedPreKey = await _dbContext.PreKeys.FirstAsync(pk => pk.PreKeyId == 10);
        Assert.True(usedPreKey.IsUsed);
        Assert.NotNull(usedPreKey.UsedAt);
    }

    [Fact]
    public async Task GetPreKeyBundleAsync_WithSpecificDeviceId_ReturnsCorrectBundle()
    {
        var device1 = new DeviceEntity
        {
            Id = Guid.NewGuid(),
            UserId = _testUserId,
            DeviceId = 1,
            RegistrationId = 11111,
            IdentityPublicKey = "identity_key_1",
            SignedPreKeyId = 1,
            SignedPreKeyPublic = "signed_prekey_1",
            SignedPreKeySignature = "signature_1",
            SignedPreKeyCreatedAt = DateTimeOffset.UtcNow,
            LastActivityAt = DateTimeOffset.UtcNow,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        var device2 = new DeviceEntity
        {
            Id = Guid.NewGuid(),
            UserId = _testUserId,
            DeviceId = 2,
            RegistrationId = 22222,
            IdentityPublicKey = "identity_key_2",
            SignedPreKeyId = 2,
            SignedPreKeyPublic = "signed_prekey_2",
            SignedPreKeySignature = "signature_2",
            SignedPreKeyCreatedAt = DateTimeOffset.UtcNow,
            LastActivityAt = DateTimeOffset.UtcNow,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.Devices.AddRange(device1, device2);
        _dbContext.PreKeys.Add(new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = device2.Id, PreKeyId = 20, PublicKey = "prekey20_device2", IsUsed = false, UploadedAt = DateTimeOffset.UtcNow });
        await _dbContext.SaveChangesAsync();

        var bundle = await _deviceService.GetPreKeyBundleAsync(_testUserId, deviceId: 2);

        Assert.NotNull(bundle);
        Assert.Equal(2, bundle.DeviceId);
        Assert.Equal(22222, bundle.RegistrationId);
    }

    [Fact]
    public async Task GetPreKeyBundleAsync_NoAvailablePreKeys_ReturnsBundleWithoutPreKey()
    {
        var device = new DeviceEntity
        {
            Id = Guid.NewGuid(),
            UserId = _testUserId,
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKeyId = 1,
            SignedPreKeyPublic = "signed_prekey",
            SignedPreKeySignature = "signature",
            SignedPreKeyCreatedAt = DateTimeOffset.UtcNow,
            LastActivityAt = DateTimeOffset.UtcNow,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.Devices.Add(device);
        await _dbContext.SaveChangesAsync();

        var bundle = await _deviceService.GetPreKeyBundleAsync(_testUserId);

        Assert.NotNull(bundle);
        Assert.Null(bundle.PreKeyId);
        Assert.Null(bundle.PreKeyPublic);
    }

    [Fact]
    public async Task GetPreKeyBundleAsync_InactiveDevice_ReturnsNull()
    {
        var device = new DeviceEntity
        {
            Id = Guid.NewGuid(),
            UserId = _testUserId,
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKeyId = 1,
            SignedPreKeyPublic = "signed_prekey",
            SignedPreKeySignature = "signature",
            SignedPreKeyCreatedAt = DateTimeOffset.UtcNow,
            LastActivityAt = DateTimeOffset.UtcNow,
            IsActive = false,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.Devices.Add(device);
        await _dbContext.SaveChangesAsync();

        var bundle = await _deviceService.GetPreKeyBundleAsync(_testUserId);

        Assert.Null(bundle);
    }

    [Fact]
    public async Task ReplenishPreKeysAsync_AddsNewPreKeys()
    {
        var device = new DeviceEntity
        {
            Id = Guid.NewGuid(),
            UserId = _testUserId,
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKeyId = 1,
            SignedPreKeyPublic = "signed_prekey",
            SignedPreKeySignature = "signature",
            SignedPreKeyCreatedAt = DateTimeOffset.UtcNow,
            LastActivityAt = DateTimeOffset.UtcNow,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.Devices.Add(device);

        _dbContext.PreKeys.AddRange(
            new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = device.Id, PreKeyId = 1, PublicKey = "prekey1", IsUsed = false, UploadedAt = DateTimeOffset.UtcNow },
            new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = device.Id, PreKeyId = 2, PublicKey = "prekey2", IsUsed = true, UploadedAt = DateTimeOffset.UtcNow, UsedAt = DateTimeOffset.UtcNow }
        );

        await _dbContext.SaveChangesAsync();

        var request = new ReplenishPreKeysRequest
        {
            DeviceId = device.Id,
            PreKeys = new List<PreKeyRequest>
            {
                new PreKeyRequest { KeyId = 1, PublicKey = "prekey1" }, // Already exists, ignored
                new PreKeyRequest { KeyId = 3, PublicKey = "prekey3" },
                new PreKeyRequest { KeyId = 4, PublicKey = "prekey4" },
                new PreKeyRequest { KeyId = 5, PublicKey = "prekey5" }
            }
        };

        var count = await _deviceService.ReplenishPreKeysAsync(_testUserId, request);

        Assert.Equal(3, count);

        var allPreKeys = await _dbContext.PreKeys.Where(pk => pk.DeviceEntityId == device.Id).ToListAsync();
        Assert.Equal(5, allPreKeys.Count);
        Assert.Contains(allPreKeys, pk => pk.PreKeyId == 3);
        Assert.Contains(allPreKeys, pk => pk.PreKeyId == 4);
        Assert.Contains(allPreKeys, pk => pk.PreKeyId == 5);
    }

    [Fact]
    public async Task ReplenishPreKeysAsync_InvalidDevice_ThrowsException()
    {
        var request = new ReplenishPreKeysRequest
        {
            DeviceId = Guid.NewGuid(),
            PreKeys = new List<PreKeyRequest>
            {
                new PreKeyRequest { KeyId = 1, PublicKey = "prekey1" }
            }
        };

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _deviceService.ReplenishPreKeysAsync(_testUserId, request));
    }

    [Fact]
    public async Task GetAvailablePreKeyCountAsync_ReturnsCorrectCount()
    {
        var device = new DeviceEntity
        {
            Id = Guid.NewGuid(),
            UserId = _testUserId,
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_key",
            SignedPreKeyId = 1,
            SignedPreKeyPublic = "signed_prekey",
            SignedPreKeySignature = "signature",
            SignedPreKeyCreatedAt = DateTimeOffset.UtcNow,
            LastActivityAt = DateTimeOffset.UtcNow,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.Devices.Add(device);

        _dbContext.PreKeys.AddRange(
            new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = device.Id, PreKeyId = 1, PublicKey = "pk1", IsUsed = false, UploadedAt = DateTimeOffset.UtcNow },
            new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = device.Id, PreKeyId = 2, PublicKey = "pk2", IsUsed = false, UploadedAt = DateTimeOffset.UtcNow },
            new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = device.Id, PreKeyId = 3, PublicKey = "pk3", IsUsed = true, UploadedAt = DateTimeOffset.UtcNow, UsedAt = DateTimeOffset.UtcNow },
            new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = device.Id, PreKeyId = 4, PublicKey = "pk4", IsUsed = false, UploadedAt = DateTimeOffset.UtcNow }
        );

        await _dbContext.SaveChangesAsync();

        var count = await _deviceService.GetAvailablePreKeyCountAsync(device.Id);

        Assert.Equal(3, count);
    }

    [Fact]
    public async Task CleanupInactiveDevicesAsync_RemovesOldDevices()
    {
        var activeDevice = new DeviceEntity
        {
            Id = Guid.NewGuid(),
            UserId = _testUserId,
            DeviceId = 1,
            RegistrationId = 11111,
            IdentityPublicKey = "active_key",
            SignedPreKeyId = 1,
            SignedPreKeyPublic = "active_signed",
            SignedPreKeySignature = "active_sig",
            SignedPreKeyCreatedAt = DateTimeOffset.UtcNow,
            LastActivityAt = DateTimeOffset.UtcNow.AddDays(-5),
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-10),
            UpdatedAt = DateTimeOffset.UtcNow
        };

        var inactiveDevice = new DeviceEntity
        {
            Id = Guid.NewGuid(),
            UserId = _testUserId,
            DeviceId = 2,
            RegistrationId = 22222,
            IdentityPublicKey = "inactive_key",
            SignedPreKeyId = 2,
            SignedPreKeyPublic = "inactive_signed",
            SignedPreKeySignature = "inactive_sig",
            SignedPreKeyCreatedAt = DateTimeOffset.UtcNow.AddDays(-100),
            LastActivityAt = DateTimeOffset.UtcNow.AddDays(-100),
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-120),
            UpdatedAt = DateTimeOffset.UtcNow.AddDays(-100)
        };

        _dbContext.Devices.AddRange(activeDevice, inactiveDevice);

        _dbContext.PreKeys.Add(new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = inactiveDevice.Id, PreKeyId = 1, PublicKey = "pk", IsUsed = false, UploadedAt = DateTimeOffset.UtcNow });
        _dbContext.Sessions.Add(new SessionEntity { Id = Guid.NewGuid(), LocalDeviceId = inactiveDevice.Id, RemoteUserId = Guid.NewGuid(), RemoteDeviceId = 3, SessionRecord = "data", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow, Version = 1, IsActive = true, LastUsedAt = DateTimeOffset.UtcNow });

        await _dbContext.SaveChangesAsync();

        var deletedCount = await _deviceService.CleanupInactiveDevicesAsync(retentionDays: 30);

        Assert.Equal(1, deletedCount);

        var remainingDevices = await _dbContext.Devices.ToListAsync();
        Assert.Single(remainingDevices);
        Assert.Equal(activeDevice.Id, remainingDevices[0].Id);

        var remainingPreKeys = await _dbContext.PreKeys.ToListAsync();
        Assert.Empty(remainingPreKeys);

        var remainingSessions = await _dbContext.Sessions.ToListAsync();
        Assert.Empty(remainingSessions);
    }
}

