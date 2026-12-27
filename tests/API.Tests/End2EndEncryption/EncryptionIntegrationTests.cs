using API.Data.Encryption;
using API.Data.Encryption.DTOs;
using API.Services.Encryption;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace API.Tests.End2EndEncryption;

// Devices, keys and sessions together
public class EncryptionIntegrationTests : IDisposable
{
    private readonly ApplicationDbContext _dbContext;
    private readonly IDeviceService _deviceService;
    private readonly SessionService _sessionService;
    private readonly Guid _user1Id = Guid.NewGuid();
    private readonly Guid _user2Id = Guid.NewGuid();

    public EncryptionIntegrationTests()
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
    public async Task DeviceRegistration_WithPreKeys_StoresAllDataCorrectly()
    {
        var request = CreateDeviceRegistrationRequest(deviceId: 1, preKeyCount: 100);

        var response = await _deviceService.RegisterDeviceAsync(_user1Id, request);

        Assert.NotEqual(Guid.Empty, response.Id);
        Assert.Equal(1, response.DeviceId);
        Assert.Equal(100, response.PreKeysStored);

        var device = await _dbContext.Devices
            .Include(d => d.PreKeys)
            .FirstOrDefaultAsync(d => d.Id == response.Id);

        Assert.NotNull(device);
        Assert.Equal(_user1Id, device.UserId);
        Assert.Equal(request.IdentityPublicKey, device.IdentityPublicKey);
        Assert.Equal(request.SignedPreKey.KeyId, device.SignedPreKeyId);
        Assert.Equal(100, device.PreKeys.Count);
        Assert.All(device.PreKeys, pk => Assert.False(pk.IsUsed));
    }

    [Fact]
    public async Task MultipleDeviceRegistration_SameUser_AllDevicesExist()
    {
        var device1Request = CreateDeviceRegistrationRequest(deviceId: 1, preKeyCount: 50);
        var device2Request = CreateDeviceRegistrationRequest(deviceId: 2, preKeyCount: 75);
        var device3Request = CreateDeviceRegistrationRequest(deviceId: 3, preKeyCount: 100);

        var response1 = await _deviceService.RegisterDeviceAsync(_user1Id, device1Request);
        var response2 = await _deviceService.RegisterDeviceAsync(_user1Id, device2Request);
        var response3 = await _deviceService.RegisterDeviceAsync(_user1Id, device3Request);

        var devices = await _deviceService.GetUserDevicesAsync(_user1Id);
        Assert.Equal(3, devices.Count);
        Assert.Contains(devices, d => d.DeviceId == 1 && d.AvailablePreKeys == 50);
        Assert.Contains(devices, d => d.DeviceId == 2 && d.AvailablePreKeys == 75);
        Assert.Contains(devices, d => d.DeviceId == 3 && d.AvailablePreKeys == 100);
    }

    [Fact]
    public async Task PreKeyBundle_ConsumesOnePreKey_MarksAsUsed()
    {
        var request = CreateDeviceRegistrationRequest(deviceId: 1, preKeyCount: 10);
        await _deviceService.RegisterDeviceAsync(_user1Id, request);

        var bundle1 = await _deviceService.GetPreKeyBundleAsync(_user1Id);
        var bundle2 = await _deviceService.GetPreKeyBundleAsync(_user1Id);

        Assert.NotNull(bundle1);
        Assert.NotNull(bundle2);
        Assert.NotNull(bundle1.PreKeyId);
        Assert.NotNull(bundle2.PreKeyId);
        Assert.NotEqual(bundle1.PreKeyId, bundle2.PreKeyId);

        var devices = await _deviceService.GetUserDevicesAsync(_user1Id);
        Assert.Equal(8, devices[0].AvailablePreKeys); // 10 - 2
    }

    [Fact]
    public async Task PreKeyBundle_AllPreKeysConsumed_ReturnsBundleWithoutPreKey()
    {
        var request = CreateDeviceRegistrationRequest(deviceId: 1, preKeyCount: 2);
        await _deviceService.RegisterDeviceAsync(_user1Id, request);

        await _deviceService.GetPreKeyBundleAsync(_user1Id);
        await _deviceService.GetPreKeyBundleAsync(_user1Id);
        var bundleWithoutPreKey = await _deviceService.GetPreKeyBundleAsync(_user1Id);

        Assert.NotNull(bundleWithoutPreKey);
        Assert.Null(bundleWithoutPreKey.PreKeyId);
        Assert.Null(bundleWithoutPreKey.PreKeyPublic);

        var devices = await _deviceService.GetUserDevicesAsync(_user1Id);
        Assert.Equal(0, devices[0].AvailablePreKeys);
    }

    [Fact]
    public async Task ReplenishPreKeys_AfterConsumption_RestoresAvailableKeys()
    {
        var request = CreateDeviceRegistrationRequest(deviceId: 1, preKeyCount: 5);
        var response = await _deviceService.RegisterDeviceAsync(_user1Id, request);

        await _deviceService.GetPreKeyBundleAsync(_user1Id);
        await _deviceService.GetPreKeyBundleAsync(_user1Id);
        await _deviceService.GetPreKeyBundleAsync(_user1Id);

        var replenishRequest = new ReplenishPreKeysRequest
        {
            DeviceId = response.Id,
            PreKeys = Enumerable.Range(100, 50)
                .Select(i => new PreKeyRequest { KeyId = i, PublicKey = $"prekey_{i}_public" })
                .ToList()
        };
        var addedCount = await _deviceService.ReplenishPreKeysAsync(_user1Id, replenishRequest);

        Assert.Equal(50, addedCount);

        var devices = await _deviceService.GetUserDevicesAsync(_user1Id);
        Assert.Equal(52, devices[0].AvailablePreKeys); // 2 left + 50 new
    }

    [Fact]
    public async Task SessionCreation_AndRetrieval_WorksCorrectly()
    {
        var device1Request = CreateDeviceRegistrationRequest(deviceId: 1, preKeyCount: 10);
        var device1Response = await _deviceService.RegisterDeviceAsync(_user1Id, device1Request);

        var device2Request = CreateDeviceRegistrationRequest(deviceId: 2, preKeyCount: 10);
        await _deviceService.RegisterDeviceAsync(_user2Id, device2Request);

        var sessionRecord = "encrypted_session_record_data_12345";

        var storedSession = await _sessionService.StoreSessionAsync(
            device1Response.Id,
            _user2Id,
            remoteDeviceId: 2,
            sessionRecord);

        Assert.NotNull(storedSession);
        Assert.Equal(device1Response.Id, storedSession.LocalDeviceId);
        Assert.Equal(_user2Id, storedSession.RemoteUserId);
        Assert.Equal(2, storedSession.RemoteDeviceId);
        Assert.Equal(1, storedSession.Version);

        var retrievedSession = await _sessionService.GetSessionAsync(
            device1Response.Id,
            _user2Id,
            remoteDeviceId: 2);

        Assert.NotNull(retrievedSession);
        Assert.Equal(sessionRecord, retrievedSession.SessionRecord);
    }

    [Fact]
    public async Task SessionUpdate_IncreasesVersion()
    {
        var deviceRequest = CreateDeviceRegistrationRequest(deviceId: 1, preKeyCount: 10);
        var deviceResponse = await _deviceService.RegisterDeviceAsync(_user1Id, deviceRequest);

        var initialRecord = "session_v1";
        var session1 = await _sessionService.StoreSessionAsync(deviceResponse.Id, _user2Id, 2, initialRecord);

        Assert.Equal(1, session1!.Version);
        Assert.Equal(initialRecord, session1.SessionRecord);

        var updatedRecord2 = "session_v2";
        var session2 = await _sessionService.StoreSessionAsync(deviceResponse.Id, _user2Id, 2, updatedRecord2);

        Assert.Equal(2, session2!.Version);
        Assert.Equal(updatedRecord2, session2.SessionRecord);

        var updatedRecord3 = "session_v3";
        var session3 = await _sessionService.StoreSessionAsync(deviceResponse.Id, _user2Id, 2, updatedRecord3);

        Assert.Equal(3, session3!.Version);
        Assert.Equal(updatedRecord3, session3.SessionRecord);
    }

    [Fact]
    public async Task DeviceDeletion_RemovesAllRelatedData()
    {
        var deviceRequest = CreateDeviceRegistrationRequest(deviceId: 1, preKeyCount: 20);
        var deviceResponse = await _deviceService.RegisterDeviceAsync(_user1Id, deviceRequest);

        await _sessionService.StoreSessionAsync(deviceResponse.Id, _user2Id, 1, "session1");
        await _sessionService.StoreSessionAsync(deviceResponse.Id, _user2Id, 2, "session2");
        await _sessionService.StoreSessionAsync(deviceResponse.Id, Guid.NewGuid(), 3, "session3");

        await _deviceService.GetPreKeyBundleAsync(_user1Id);
        await _deviceService.GetPreKeyBundleAsync(_user1Id);

        var deleted = await _deviceService.DeleteDeviceAsync(_user1Id, deviceResponse.Id);

        Assert.True(deleted);

        var device = await _dbContext.Devices.FindAsync(deviceResponse.Id);
        Assert.Null(device);

        var preKeys = await _dbContext.PreKeys
            .Where(pk => pk.DeviceEntityId == deviceResponse.Id)
            .ToListAsync();
        Assert.Empty(preKeys);

        var sessions = await _dbContext.Sessions
            .Where(s => s.LocalDeviceId == deviceResponse.Id)
            .ToListAsync();
        Assert.Empty(sessions);
    }

    [Fact]
    public async Task CompleteEncryptionWorkflow_TwoUsers_EstablishCommunication()
    {
        var user1Device = CreateDeviceRegistrationRequest(deviceId: 1, preKeyCount: 100);
        var user1Response = await _deviceService.RegisterDeviceAsync(_user1Id, user1Device);

        var user2Device = CreateDeviceRegistrationRequest(deviceId: 1, preKeyCount: 100);
        var user2Response = await _deviceService.RegisterDeviceAsync(_user2Id, user2Device);

        var user2Bundle = await _deviceService.GetPreKeyBundleAsync(_user2Id);
        Assert.NotNull(user2Bundle);
        Assert.NotNull(user2Bundle.PreKeyId);

        var sessionRecord = $"session_from_{_user1Id}_to_{_user2Id}";
        var session = await _sessionService.StoreSessionAsync(
            user1Response.Id,
            _user2Id,
            user2Bundle.DeviceId,
            sessionRecord);

        Assert.NotNull(session);

        var user2Devices = await _deviceService.GetUserDevicesAsync(_user2Id);
        Assert.Equal(99, user2Devices[0].AvailablePreKeys);

        var retrievedSession = await _sessionService.GetSessionAsync(
            user1Response.Id,
            _user2Id,
            user2Bundle.DeviceId);
        Assert.NotNull(retrievedSession);
        Assert.Equal(sessionRecord, retrievedSession.SessionRecord);
    }

    [Fact]
    public async Task MultipleDevices_SeparateSessions_IndependentManagement()
    {
        var user1Device1 = CreateDeviceRegistrationRequest(deviceId: 1, preKeyCount: 50);
        var user1Device1Response = await _deviceService.RegisterDeviceAsync(_user1Id, user1Device1);

        var user1Device2 = CreateDeviceRegistrationRequest(deviceId: 2, preKeyCount: 50);
        var user1Device2Response = await _deviceService.RegisterDeviceAsync(_user1Id, user1Device2);

        var user2Device = CreateDeviceRegistrationRequest(deviceId: 1, preKeyCount: 50);
        var user2Response = await _deviceService.RegisterDeviceAsync(_user2Id, user2Device);

        var session1 = await _sessionService.StoreSessionAsync(
            user1Device1Response.Id, _user2Id, 1, "session_from_device1");

        var session2 = await _sessionService.StoreSessionAsync(
            user1Device2Response.Id, _user2Id, 1, "session_from_device2");

        Assert.NotNull(session1);
        Assert.NotNull(session2);
        Assert.NotEqual(session1.Id, session2.Id);

        var retrievedSession1 = await _sessionService.GetSessionAsync(
            user1Device1Response.Id, _user2Id, 1);
        var retrievedSession2 = await _sessionService.GetSessionAsync(
            user1Device2Response.Id, _user2Id, 1);

        Assert.Equal("session_from_device1", retrievedSession1!.SessionRecord);
        Assert.Equal("session_from_device2", retrievedSession2!.SessionRecord);
    }

    [Fact]
    public async Task PreKeyCount_RealTime_AccurateAfterOperations()
    {
        var request = CreateDeviceRegistrationRequest(deviceId: 1, preKeyCount: 25);
        var response = await _deviceService.RegisterDeviceAsync(_user1Id, request);

        var count1 = await _deviceService.GetAvailablePreKeyCountAsync(response.Id);
        Assert.Equal(25, count1);

        for (int i = 0; i < 5; i++)
        {
            await _deviceService.GetPreKeyBundleAsync(_user1Id);
        }

        var count2 = await _deviceService.GetAvailablePreKeyCountAsync(response.Id);
        Assert.Equal(20, count2);

        var replenishRequest = new ReplenishPreKeysRequest
        {
            DeviceId = response.Id,
            PreKeys = Enumerable.Range(100, 30)
                .Select(i => new PreKeyRequest { KeyId = i, PublicKey = $"pk_{i}" })
                .ToList()
        };
        await _deviceService.ReplenishPreKeysAsync(_user1Id, replenishRequest);

        var count3 = await _deviceService.GetAvailablePreKeyCountAsync(response.Id);
        Assert.Equal(50, count3); // 20 + 30
    }

    [Fact]
    public async Task InactiveDeviceCleanup_RemovesOldDevices_PreservesActive()
    {
        var activeRequest = CreateDeviceRegistrationRequest(deviceId: 1, preKeyCount: 10);
        var activeResponse = await _deviceService.RegisterDeviceAsync(_user1Id, activeRequest);

        var oldRequest = CreateDeviceRegistrationRequest(deviceId: 2, preKeyCount: 10);
        var oldResponse = await _deviceService.RegisterDeviceAsync(_user1Id, oldRequest);

        var oldDevice = await _dbContext.Devices.FindAsync(oldResponse.Id);
        oldDevice!.LastActivityAt = DateTimeOffset.UtcNow.AddDays(-100);
        await _dbContext.SaveChangesAsync();

        var deletedCount = await _deviceService.CleanupInactiveDevicesAsync(retentionDays: 30);

        Assert.Equal(1, deletedCount);

        var remainingDevices = await _deviceService.GetUserDevicesAsync(_user1Id);
        Assert.Single(remainingDevices);
        Assert.Equal(1, remainingDevices[0].DeviceId);
    }

    [Fact]
    public async Task DeviceReregistration_UpdatesIdentityKeys_ReplacesPreKeys()
    {
        var initialRequest = CreateDeviceRegistrationRequest(deviceId: 1, preKeyCount: 10);
        var initialResponse = await _deviceService.RegisterDeviceAsync(_user1Id, initialRequest);

        await _deviceService.GetPreKeyBundleAsync(_user1Id);
        await _deviceService.GetPreKeyBundleAsync(_user1Id);

        var newRequest = new RegisterDeviceRequest
        {
            DeviceId = 1,
            DeviceName = "Updated Device Name",
            RegistrationId = 99999,
            IdentityPublicKey = "new_identity_key_base64",
            SignedPreKey = new SignedPreKeyRequest
            {
                KeyId = 10,
                PublicKey = "new_signed_prekey",
                Signature = "new_signature"
            },
            PreKeys = Enumerable.Range(200, 15)
                .Select(i => new PreKeyRequest { KeyId = i, PublicKey = $"new_prekey_{i}" })
                .ToList()
        };
        var newResponse = await _deviceService.RegisterDeviceAsync(_user1Id, newRequest);

        Assert.Equal(initialResponse.Id, newResponse.Id);
        Assert.Equal(15, newResponse.PreKeysStored);

        var device = await _dbContext.Devices.Include(d => d.PreKeys).FirstAsync(d => d.Id == initialResponse.Id);
        Assert.Equal("new_identity_key_base64", device.IdentityPublicKey);
        Assert.Equal(99999, device.RegistrationId);
        Assert.Equal(15, device.PreKeys.Count);
        Assert.All(device.PreKeys, pk => Assert.False(pk.IsUsed));
        Assert.All(device.PreKeys, pk => Assert.True(pk.PreKeyId >= 200));
    }

    private RegisterDeviceRequest CreateDeviceRegistrationRequest(int deviceId, int preKeyCount)
    {
        return new RegisterDeviceRequest
        {
            DeviceId = deviceId,
            DeviceName = $"Test Device {deviceId}",
            RegistrationId = 10000 + deviceId,
            IdentityPublicKey = $"identity_key_{deviceId}_base64",
            SignedPreKey = new SignedPreKeyRequest
            {
                KeyId = deviceId,
                PublicKey = $"signed_prekey_{deviceId}_public",
                Signature = $"signature_{deviceId}"
            },
            PreKeys = Enumerable.Range(1, preKeyCount)
                .Select(i => new PreKeyRequest
                {
                    KeyId = i,
                    PublicKey = $"prekey_{deviceId}_{i}_public_base64"
                })
                .ToList()
        };
    }
}

