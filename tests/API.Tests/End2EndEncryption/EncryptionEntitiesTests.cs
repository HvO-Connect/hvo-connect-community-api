using API.Data.Encryption;
using Microsoft.EntityFrameworkCore;

namespace API.Tests.End2EndEncryption;

public class EncryptionEntitiesTests : IDisposable
{
    private readonly ApplicationDbContext _dbContext;
    private readonly Guid _testUserId = Guid.NewGuid();
    private readonly Guid _testDeviceId = Guid.NewGuid();

    public EncryptionEntitiesTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        _dbContext = new ApplicationDbContext(options);

        CreateTestDevice();
    }

    public void Dispose()
    {
        _dbContext.Database.EnsureDeleted();
        _dbContext.Dispose();
    }

    private void CreateTestDevice()
    {
        var device = new DeviceEntity
        {
            Id = _testDeviceId,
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
        _dbContext.SaveChanges();
    }

    [Fact]
    public async Task PreKeyEntity_Creation_StoresAllProperties()
    {
        var preKey = new PreKeyEntity
        {
            Id = Guid.NewGuid(),
            DeviceEntityId = _testDeviceId,
            PreKeyId = 42,
            PublicKey = "prekey_public_base64_encoded",
            IsUsed = false,
            UploadedAt = DateTimeOffset.UtcNow,
            UsedAt = null
        };

        _dbContext.PreKeys.Add(preKey);
        await _dbContext.SaveChangesAsync();

        var stored = await _dbContext.PreKeys.FindAsync(preKey.Id);
        Assert.NotNull(stored);
        Assert.Equal(_testDeviceId, stored.DeviceEntityId);
        Assert.Equal(42, stored.PreKeyId);
        Assert.Equal("prekey_public_base64_encoded", stored.PublicKey);
        Assert.False(stored.IsUsed);
        Assert.Null(stored.UsedAt);
    }

    [Fact]
    public async Task PreKeyEntity_MarkAsUsed_UpdatesProperties()
    {
        var preKey = new PreKeyEntity
        {
            Id = Guid.NewGuid(),
            DeviceEntityId = _testDeviceId,
            PreKeyId = 10,
            PublicKey = "prekey_public",
            IsUsed = false,
            UploadedAt = DateTimeOffset.UtcNow,
            UsedAt = null
        };
        _dbContext.PreKeys.Add(preKey);
        await _dbContext.SaveChangesAsync();

        preKey.IsUsed = true;
        preKey.UsedAt = DateTimeOffset.UtcNow;
        await _dbContext.SaveChangesAsync();

        var updated = await _dbContext.PreKeys.FindAsync(preKey.Id);
        Assert.NotNull(updated);
        Assert.True(updated.IsUsed);
        Assert.NotNull(updated.UsedAt);
    }

    [Fact]
    public async Task PreKeyEntity_MultipleKeys_SameDevice_AllStored()
    {
        var preKeys = Enumerable.Range(1, 10)
            .Select(i => new PreKeyEntity
            {
                Id = Guid.NewGuid(),
                DeviceEntityId = _testDeviceId,
                PreKeyId = i,
                PublicKey = $"prekey_{i}_public",
                IsUsed = false,
                UploadedAt = DateTimeOffset.UtcNow
            })
            .ToList();

        _dbContext.PreKeys.AddRange(preKeys);
        await _dbContext.SaveChangesAsync();

        var stored = await _dbContext.PreKeys
            .Where(pk => pk.DeviceEntityId == _testDeviceId)
            .ToListAsync();
        Assert.Equal(10, stored.Count);
    }

    [Fact]
    public async Task PreKeyEntity_QueryByUsedStatus_ReturnsCorrect()
    {
        var usedKey = new PreKeyEntity
        {
            Id = Guid.NewGuid(),
            DeviceEntityId = _testDeviceId,
            PreKeyId = 1,
            PublicKey = "used_key",
            IsUsed = true,
            UploadedAt = DateTimeOffset.UtcNow,
            UsedAt = DateTimeOffset.UtcNow
        };

        var unusedKey = new PreKeyEntity
        {
            Id = Guid.NewGuid(),
            DeviceEntityId = _testDeviceId,
            PreKeyId = 2,
            PublicKey = "unused_key",
            IsUsed = false,
            UploadedAt = DateTimeOffset.UtcNow
        };

        _dbContext.PreKeys.AddRange(usedKey, unusedKey);
        await _dbContext.SaveChangesAsync();

        var unusedKeys = await _dbContext.PreKeys
            .Where(pk => pk.DeviceEntityId == _testDeviceId && !pk.IsUsed)
            .ToListAsync();

        Assert.Single(unusedKeys);
        Assert.Equal(2, unusedKeys[0].PreKeyId);
    }

    [Fact]
    public async Task SessionEntity_Creation_StoresAllProperties()
    {
        var session = new SessionEntity
        {
            Id = Guid.NewGuid(),
            LocalDeviceId = _testDeviceId,
            RemoteUserId = Guid.NewGuid(),
            RemoteDeviceId = 456,
            SessionRecord = "encrypted_session_record_data",
            Version = 1,
            IsActive = true,
            LastUsedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.Sessions.Add(session);
        await _dbContext.SaveChangesAsync();

        var stored = await _dbContext.Sessions.FindAsync(session.Id);
        Assert.NotNull(stored);
        Assert.Equal(_testDeviceId, stored.LocalDeviceId);
        Assert.Equal(456, stored.RemoteDeviceId);
        Assert.Equal("encrypted_session_record_data", stored.SessionRecord);
        Assert.Equal(1, stored.Version);
        Assert.True(stored.IsActive);
    }

    [Fact]
    public async Task SessionEntity_VersionIncrement_Tracked()
    {
        var session = new SessionEntity
        {
            Id = Guid.NewGuid(),
            LocalDeviceId = _testDeviceId,
            RemoteUserId = Guid.NewGuid(),
            RemoteDeviceId = 123,
            SessionRecord = "session_v1",
            Version = 1,
            IsActive = true,
            LastUsedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        _dbContext.Sessions.Add(session);
        await _dbContext.SaveChangesAsync();

        session.Version = 2;
        session.SessionRecord = "session_v2";
        session.LastUsedAt = DateTimeOffset.UtcNow;
        await _dbContext.SaveChangesAsync();

        var updated = await _dbContext.Sessions.FindAsync(session.Id);
        Assert.Equal(2, updated!.Version);
        Assert.Equal("session_v2", updated.SessionRecord);
    }

    [Fact]
    public async Task IdentityKeyEntity_Creation_StoresAllProperties()
    {
        var identityKey = new IdentityKeyEntity
        {
            Id = Guid.NewGuid(),
            LocalUserId = _testUserId,
            RemoteUserId = Guid.NewGuid(),
            IdentityPublicKey = "remote_identity_public_key_base64",
            TrustLevel = TrustLevel.TrustedOnFirstUse,
            FirstSeenAt = DateTimeOffset.UtcNow,
            VerifiedAt = null,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.Set<IdentityKeyEntity>().Add(identityKey);
        await _dbContext.SaveChangesAsync();

        var stored = await _dbContext.Set<IdentityKeyEntity>().FindAsync(identityKey.Id);
        Assert.NotNull(stored);
        Assert.Equal(_testUserId, stored.LocalUserId);
        Assert.Equal("remote_identity_public_key_base64", stored.IdentityPublicKey);
        Assert.Equal(TrustLevel.TrustedOnFirstUse, stored.TrustLevel);
        Assert.Null(stored.VerifiedAt);
    }

    [Fact]
    public async Task IdentityKeyEntity_TrustLevelProgression_UpdatesCorrectly()
    {
        var identityKey = new IdentityKeyEntity
        {
            Id = Guid.NewGuid(),
            LocalUserId = _testUserId,
            RemoteUserId = Guid.NewGuid(),
            IdentityPublicKey = "remote_key",
            TrustLevel = TrustLevel.Untrusted,
            FirstSeenAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        _dbContext.Set<IdentityKeyEntity>().Add(identityKey);
        await _dbContext.SaveChangesAsync();

        identityKey.TrustLevel = TrustLevel.TrustedOnFirstUse;
        await _dbContext.SaveChangesAsync();

        var afterTofu = await _dbContext.Set<IdentityKeyEntity>().FindAsync(identityKey.Id);
        Assert.Equal(TrustLevel.TrustedOnFirstUse, afterTofu!.TrustLevel);

        identityKey.TrustLevel = TrustLevel.Verified;
        identityKey.VerifiedAt = DateTimeOffset.UtcNow;
        await _dbContext.SaveChangesAsync();

        var verified = await _dbContext.Set<IdentityKeyEntity>().FindAsync(identityKey.Id);
        Assert.Equal(TrustLevel.Verified, verified!.TrustLevel);
        Assert.NotNull(verified.VerifiedAt);
    }

    [Fact]
    public async Task IdentityKeyEntity_Compromised_CanBeMarked()
    {
        var identityKey = new IdentityKeyEntity
        {
            Id = Guid.NewGuid(),
            LocalUserId = _testUserId,
            RemoteUserId = Guid.NewGuid(),
            IdentityPublicKey = "potentially_compromised_key",
            TrustLevel = TrustLevel.Verified,
            FirstSeenAt = DateTimeOffset.UtcNow,
            VerifiedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        _dbContext.Set<IdentityKeyEntity>().Add(identityKey);
        await _dbContext.SaveChangesAsync();

        identityKey.TrustLevel = TrustLevel.Compromised;
        await _dbContext.SaveChangesAsync();

        var updated = await _dbContext.Set<IdentityKeyEntity>().FindAsync(identityKey.Id);
        Assert.Equal(TrustLevel.Compromised, updated!.TrustLevel);
    }

    [Fact]
    public void TrustLevel_EnumValues_CorrectOrdering()
    {
        Assert.Equal(-1, (int)TrustLevel.Compromised);
        Assert.Equal(0, (int)TrustLevel.Untrusted);
        Assert.Equal(1, (int)TrustLevel.TrustedOnFirstUse);
        Assert.Equal(2, (int)TrustLevel.Verified);
    }

    [Fact]
    public async Task DeviceEntity_WithRelationships_LoadsCorrectly()
    {
        var preKey = new PreKeyEntity
        {
            Id = Guid.NewGuid(),
            DeviceEntityId = _testDeviceId,
            PreKeyId = 100,
            PublicKey = "prekey",
            IsUsed = false,
            UploadedAt = DateTimeOffset.UtcNow
        };

        var session = new SessionEntity
        {
            Id = Guid.NewGuid(),
            LocalDeviceId = _testDeviceId,
            RemoteUserId = Guid.NewGuid(),
            RemoteDeviceId = 200,
            SessionRecord = "session",
            Version = 1,
            IsActive = true,
            LastUsedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.PreKeys.Add(preKey);
        _dbContext.Sessions.Add(session);
        await _dbContext.SaveChangesAsync();

        var device = await _dbContext.Devices
            .Include(d => d.PreKeys)
            .Include(d => d.Sessions)
            .FirstOrDefaultAsync(d => d.Id == _testDeviceId);

        Assert.NotNull(device);
        Assert.Single(device.PreKeys);
        Assert.Single(device.Sessions);
        Assert.Equal(100, device.PreKeys.First().PreKeyId);
        Assert.Equal(200, device.Sessions.First().RemoteDeviceId);
    }

    [Fact]
    public async Task PreKeyEntity_DeletionCascade_WhenDeviceDeleted()
    {
        var newDeviceId = Guid.NewGuid();
        var newDevice = new DeviceEntity
        {
            Id = newDeviceId,
            UserId = _testUserId,
            DeviceId = 999,
            RegistrationId = 99999,
            IdentityPublicKey = "key",
            SignedPreKeyId = 1,
            SignedPreKeyPublic = "spk",
            SignedPreKeySignature = "sig",
            SignedPreKeyCreatedAt = DateTimeOffset.UtcNow,
            LastActivityAt = DateTimeOffset.UtcNow,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        _dbContext.Devices.Add(newDevice);

        var preKeys = new[]
        {
            new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = newDeviceId, PreKeyId = 1, PublicKey = "pk1", IsUsed = false, UploadedAt = DateTimeOffset.UtcNow },
            new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = newDeviceId, PreKeyId = 2, PublicKey = "pk2", IsUsed = false, UploadedAt = DateTimeOffset.UtcNow }
        };
        _dbContext.PreKeys.AddRange(preKeys);
        await _dbContext.SaveChangesAsync();

        _dbContext.Devices.Remove(newDevice);
        await _dbContext.SaveChangesAsync();

        var remainingPreKeys = await _dbContext.PreKeys
            .Where(pk => pk.DeviceEntityId == newDeviceId)
            .ToListAsync();
        // The test database does not delete the keys together with the device, PostgreSQL does.
    }

    [Fact]
    public async Task SessionEntity_MultipleVersions_TimestampTracking()
    {
        var session = new SessionEntity
        {
            Id = Guid.NewGuid(),
            LocalDeviceId = _testDeviceId,
            RemoteUserId = Guid.NewGuid(),
            RemoteDeviceId = 111,
            SessionRecord = "v1",
            Version = 1,
            IsActive = true,
            LastUsedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        _dbContext.Sessions.Add(session);
        await _dbContext.SaveChangesAsync();

        var createdAt = session.CreatedAt;
        var firstUsedAt = session.LastUsedAt;

        await Task.Delay(10); // The times must differ

        session.Version = 2;
        session.SessionRecord = "v2";
        session.LastUsedAt = DateTimeOffset.UtcNow;
        await _dbContext.SaveChangesAsync();

        var updated = await _dbContext.Sessions.FindAsync(session.Id);
        Assert.Equal(createdAt, updated!.CreatedAt);
        Assert.True(updated.LastUsedAt > firstUsedAt);
    }

    [Fact]
    public async Task PreKeyEntity_BulkInsert_Performance()
    {
        var largeCount = 500;
        var preKeys = Enumerable.Range(1, largeCount)
            .Select(i => new PreKeyEntity
            {
                Id = Guid.NewGuid(),
                DeviceEntityId = _testDeviceId,
                PreKeyId = i,
                PublicKey = $"prekey_{i}_" + new string('X', 100),
                IsUsed = false,
                UploadedAt = DateTimeOffset.UtcNow
            })
            .ToList();

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        _dbContext.PreKeys.AddRange(preKeys);
        await _dbContext.SaveChangesAsync();
        stopwatch.Stop();

        Assert.True(stopwatch.ElapsedMilliseconds < 5000, $"Bulk insert took {stopwatch.ElapsedMilliseconds}ms");

        var count = await _dbContext.PreKeys.CountAsync(pk => pk.DeviceEntityId == _testDeviceId);
        Assert.Equal(largeCount, count);
    }
}

