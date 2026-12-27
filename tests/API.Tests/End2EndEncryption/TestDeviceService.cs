using System.Security.Cryptography;
using API.Data.Encryption;
using API.Data.Encryption.DTOs;
using API.Services.Encryption;
using Microsoft.EntityFrameworkCore;

namespace API.Tests.End2EndEncryption;

// Simple DeviceService for tests, because the test database supports neither transactions nor SQL.
public class TestDeviceService : IDeviceService
{
    private readonly ApplicationDbContext _db;

    public TestDeviceService(ApplicationDbContext db)
    {
        _db = db;
    }

        private void ValidatePreKeysInput(Guid userId, int deviceId, IList<PreKeyRequest>? preKeys, int minRequired)
        {
            var requiredCount = Math.Max(0, minRequired);
            if (preKeys is null || preKeys.Count < requiredCount)
            {
                throw new ArgumentException($"At least {requiredCount} PreKey(s) must be provided.");
            }

            var duplicateIds = preKeys
                .GroupBy(pk => pk.KeyId)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToArray();
            if (duplicateIds.Length > 0)
                throw new ArgumentException($"PreKeyIds must be unique. Duplicates: {string.Join(", ", duplicateIds)}");

            foreach (var pk in preKeys)
            {
                if (pk.KeyId <= 0)
                    throw new ArgumentException($"PreKey {pk.KeyId}: KeyId must be > 0.");
                if (string.IsNullOrWhiteSpace(pk.PublicKey))
                    throw new ArgumentException($"PreKey {pk.KeyId}.PublicKey must not be empty or placeholder.");
            }
        }

    public async Task<RegisterDeviceResponse> RegisterDeviceAsync(Guid userId, RegisterDeviceRequest request, CancellationToken cancellationToken = default)
    {
        ValidatePreKeysInput(userId, request.DeviceId, request.PreKeys, 0);

        var existing = await _db.Devices.FirstOrDefaultAsync(d => d.UserId == userId && d.DeviceId == request.DeviceId, cancellationToken);
        if (existing != null)
        {
            existing.IdentityPublicKey = request.IdentityPublicKey;
            existing.RegistrationId = request.RegistrationId;
            existing.SignedPreKeyId = request.SignedPreKey.KeyId;
            existing.SignedPreKeyPublic = request.SignedPreKey.PublicKey;
            existing.SignedPreKeySignature = request.SignedPreKey.Signature;
            existing.SignedPreKeyPrivate = request.SignedPreKey.PrivateKey;
            existing.SignedPreKeyCreatedAt = DateTimeOffset.UtcNow;
            existing.DeviceName = request.DeviceName;
            existing.LastActivityAt = DateTimeOffset.UtcNow;
            existing.IsActive = true;

            var oldPreKeys = await _db.PreKeys.Where(p => p.DeviceEntityId == existing.Id).ToListAsync(cancellationToken);
            if (oldPreKeys.Count > 0)
                _db.PreKeys.RemoveRange(oldPreKeys);

            var newPreKeys = request.PreKeys.Select(pk => new PreKeyEntity
            {
                Id = Guid.NewGuid(),
                DeviceEntityId = existing.Id,
                PreKeyId = pk.KeyId,
                PublicKey = pk.PublicKey,
                IsUsed = false,
                UploadedAt = DateTimeOffset.UtcNow
            }).ToList();
            if (newPreKeys.Count > 0)
                await _db.PreKeys.AddRangeAsync(newPreKeys, cancellationToken);

            await _db.SaveChangesAsync(cancellationToken);

            return new RegisterDeviceResponse
            {
                Id = existing.Id,
                DeviceId = existing.DeviceId,
                PreKeysStored = newPreKeys.Count,
                RegisteredAt = existing.CreatedAt
            };
        }

        var device = new DeviceEntity
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            DeviceId = request.DeviceId,
            DeviceName = request.DeviceName,
            RegistrationId = request.RegistrationId,
            IdentityPublicKey = request.IdentityPublicKey,
            SignedPreKeyId = request.SignedPreKey.KeyId,
            SignedPreKeyPublic = request.SignedPreKey.PublicKey,
            SignedPreKeySignature = request.SignedPreKey.Signature,
            SignedPreKeyPrivate = request.SignedPreKey.PrivateKey,
            SignedPreKeyCreatedAt = DateTimeOffset.UtcNow,
            LastActivityAt = DateTimeOffset.UtcNow,
            IsActive = true
        };

        var preKeys = request.PreKeys.Select(pk => new PreKeyEntity
        {
            Id = Guid.NewGuid(),
            DeviceEntityId = device.Id,
            PreKeyId = pk.KeyId,
            PublicKey = pk.PublicKey,
            IsUsed = false,
            UploadedAt = DateTimeOffset.UtcNow
        }).ToList();
        device.PreKeys = preKeys;

        await _db.Devices.AddAsync(device, cancellationToken);
        if (preKeys.Count > 0)
            await _db.PreKeys.AddRangeAsync(preKeys, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);

        return new RegisterDeviceResponse
        {
            Id = device.Id,
            DeviceId = device.DeviceId,
            PreKeysStored = preKeys.Count,
            RegisteredAt = device.CreatedAt
        };
    }

    public async Task<bool> DeleteDeviceAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken = default)
    {
        var device = await _db.Devices.FirstOrDefaultAsync(d => d.Id == deviceId && d.UserId == userId, cancellationToken);
        if (device == null) return false;

        var sessionsLocal = await _db.Sessions.Where(s => s.LocalDeviceId == device.Id).ToListAsync(cancellationToken);
        if (sessionsLocal.Count > 0) _db.Sessions.RemoveRange(sessionsLocal);

        var sessionsRemote = await _db.Sessions.Where(s => s.RemoteUserId == device.UserId && s.RemoteDeviceId == device.DeviceId).ToListAsync(cancellationToken);
        if (sessionsRemote.Count > 0) _db.Sessions.RemoveRange(sessionsRemote);

        var preKeys = await _db.PreKeys.Where(p => p.DeviceEntityId == device.Id).ToListAsync(cancellationToken);
        if (preKeys.Count > 0) _db.PreKeys.RemoveRange(preKeys);

        _db.Devices.Remove(device);
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<IList<DeviceSummary>> GetUserDevicesAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return await _db.Devices.Where(d => d.UserId == userId)
            .Select(d => new DeviceSummary
            {
                Id = d.Id,
                DeviceId = d.DeviceId,
                DeviceName = d.DeviceName,
                RegisteredAt = d.CreatedAt,
                LastActivityAt = d.LastActivityAt,
                IsActive = d.IsActive,
                AvailablePreKeys = d.PreKeys.Count(p => !p.IsUsed)
            }).ToListAsync(cancellationToken);
    }

    public async Task<PreKeyBundleResponse?> GetPreKeyBundleAsync(Guid userId, int? deviceId = null, CancellationToken cancellationToken = default)
    {
        var query = _db.Devices.Where(d => d.UserId == userId && d.IsActive);
        if (deviceId.HasValue) query = query.Where(d => d.DeviceId == deviceId.Value);
        var device = await query.FirstOrDefaultAsync(cancellationToken);
        if (device == null) return null;

        var preKey = await _db.PreKeys.Where(p => p.DeviceEntityId == device.Id && !p.IsUsed)
            .OrderBy(p => p.PreKeyId)
            .FirstOrDefaultAsync(cancellationToken);
        if (preKey != null)
        {
            preKey.IsUsed = true;
            preKey.UsedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);
        }

        return new PreKeyBundleResponse
        {
            UserId = device.UserId,
            DeviceId = device.DeviceId,
            RegistrationId = device.RegistrationId,
            IdentityPublicKey = device.IdentityPublicKey,
            SignedPreKeyId = device.SignedPreKeyId,
            SignedPreKeyPublic = device.SignedPreKeyPublic,
            SignedPreKeySignature = device.SignedPreKeySignature,
            PreKeyId = preKey?.PreKeyId,
            PreKeyPublic = preKey?.PublicKey
        };
    }

    public async Task<int> ReplenishPreKeysAsync(Guid userId, ReplenishPreKeysRequest request, CancellationToken cancellationToken = default)
    {
        var device = await _db.Devices.FirstOrDefaultAsync(d => d.Id == request.DeviceId && d.UserId == userId, cancellationToken);
        if (device == null) throw new InvalidOperationException("Device not found");

        ValidatePreKeysInput(userId, device.DeviceId, request.PreKeys, 1);

        var existingKeyIds = await _db.PreKeys.Where(p => p.DeviceEntityId == device.Id && !p.IsUsed).Select(p => p.PreKeyId).ToListAsync(cancellationToken);
        var newPreKeys = request.PreKeys.Where(pk => !existingKeyIds.Contains(pk.KeyId))
            .Select(pk => new PreKeyEntity { Id = Guid.NewGuid(), DeviceEntityId = device.Id, PreKeyId = pk.KeyId, PublicKey = pk.PublicKey, IsUsed = false, UploadedAt = DateTimeOffset.UtcNow }).ToList();
        if (newPreKeys.Count > 0)
        {
            await _db.PreKeys.AddRangeAsync(newPreKeys, cancellationToken);
            await _db.SaveChangesAsync(cancellationToken);
        }
        return newPreKeys.Count;
    }

    public async Task UpdateDeviceActivityAsync(Guid deviceId, CancellationToken cancellationToken = default)
    {
        var device = await _db.Devices.FirstOrDefaultAsync(d => d.Id == deviceId, cancellationToken);
        if (device != null)
        {
            device.LastActivityAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<int> GetAvailablePreKeyCountAsync(Guid deviceId, CancellationToken cancellationToken = default)
    {
        return await _db.PreKeys.CountAsync(p => p.DeviceEntityId == deviceId && !p.IsUsed, cancellationToken);
    }

    public async Task<int> CleanupInactiveDevicesAsync(int retentionDays, CancellationToken cancellationToken = default)
    {
        var cutoffDate = DateTimeOffset.UtcNow.AddDays(-retentionDays);
        var inactiveDevices = await DeviceService.FindInactiveDevices(_db, cutoffDate).ToListAsync(cancellationToken);
        if (inactiveDevices.Count == 0) return 0;

        foreach (var device in inactiveDevices)
        {
            var sessionsLocal = await _db.Sessions.Where(s => s.LocalDeviceId == device.Id).ToListAsync(cancellationToken);
            if (sessionsLocal.Count > 0) _db.Sessions.RemoveRange(sessionsLocal);

            var sessionsRemote = await _db.Sessions.Where(s => s.RemoteUserId == device.UserId && s.RemoteDeviceId == device.DeviceId).ToListAsync(cancellationToken);
            if (sessionsRemote.Count > 0) _db.Sessions.RemoveRange(sessionsRemote);

            var preKeys = await _db.PreKeys.Where(p => p.DeviceEntityId == device.Id).ToListAsync(cancellationToken);
            if (preKeys.Count > 0) _db.PreKeys.RemoveRange(preKeys);

            _db.Devices.Remove(device);
        }

        await _db.SaveChangesAsync(cancellationToken);
        return inactiveDevices.Count;
    }

    public async Task<(string? PublicKey, string? PrivateKey)> GetSignedPreKeyAsync(Guid deviceEntityId, CancellationToken cancellationToken = default)
    {
        var device = await _db.Devices.Where(d => d.Id == deviceEntityId).Select(d => new { d.SignedPreKeyPublic, d.SignedPreKeyPrivate }).FirstOrDefaultAsync(cancellationToken);
        return device is null ? (null, null) : (device.SignedPreKeyPublic, device.SignedPreKeyPrivate);
    }

    public async Task<string?> GetPreKeyPublicAsync(Guid deviceEntityId, int preKeyId, CancellationToken cancellationToken = default)
    {
        return await _db.PreKeys.Where(p => p.DeviceEntityId == deviceEntityId && p.PreKeyId == preKeyId).Select(p => p.PublicKey).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<string?> GetPreKeyPrivateKeyAsync(Guid deviceEntityId, int preKeyId, CancellationToken cancellationToken = default)
    {
        return await _db.PreKeys.Where(p => p.DeviceEntityId == deviceEntityId && p.PreKeyId == preKeyId).Select(p => p.PrivateKey).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<(string? PublicKey, string? PrivateKey)> GetIdentityKeyAsync(Guid deviceEntityId, CancellationToken cancellationToken = default)
    {
        var device = await _db.Devices.Where(d => d.Id == deviceEntityId).Select(d => new { d.IdentityPublicKey, d.IdentityPrivateKey }).FirstOrDefaultAsync(cancellationToken);
        return device is null ? (null, null) : (device.IdentityPublicKey, device.IdentityPrivateKey);
    }

    public (string PublicKeyBase64, string PrivateKeyBase64) GenerateKeyPair()
    {
        var pub = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var priv = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        return (pub, priv);
    }

    public List<(int KeyId, string PublicKey, string PrivateKey)> GenerateOneTimePreKeys(int count)
    {
        var rnd = new Random();
        var keys = new List<(int, string, string)>();
        for (int i = 0; i < count; i++)
        {
            var id = rnd.Next(1, int.MaxValue);
            var pub = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var priv = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            keys.Add((id, pub, priv));
        }
        return keys;
    }
}
