using API.Data.Encryption;
using API.Data.Encryption.DTOs;
using API.Services.Encryption.Impl;
using libsignal.ecc;
using libsignal.util;
using Microsoft.EntityFrameworkCore;
using System.Data;
using Microsoft.Extensions.Options;
namespace API.Services.Encryption;
public class DeviceService : IDeviceService
{
    private readonly ApplicationDbContext _dbContext;
    private readonly ILogger<DeviceService> _logger;
    private readonly SignalProtocolOptions _signalOptions;
    public DeviceService(ApplicationDbContext dbContext, ILogger<DeviceService> logger, IOptions<SignalProtocolOptions> signalOptions)
    {
        _dbContext = dbContext;
        _logger = logger;
        _signalOptions = signalOptions.Value;
    }
    private void ValidateRegisterRequest(Guid userId, RegisterDeviceRequest request)
    {
        if (SignalKeyMaterialValidator.IsPlaceholder(request.IdentityPublicKey))
        {
            _logger.LogWarning("RegisterDevice rejected for userId={UserId} deviceId={DeviceId}: IdentityPublicKey is placeholder/empty.", userId, request.DeviceId);
            throw new ArgumentException("IdentityPublicKey must not be empty or placeholder.");
        }

        if (SignalKeyMaterialValidator.IsPlaceholder(request.SignedPreKey.PublicKey))
        {
            _logger.LogWarning("RegisterDevice rejected for userId={UserId} deviceId={DeviceId}: SignedPreKey.PublicKey is placeholder/empty.", userId, request.DeviceId);
            throw new ArgumentException("SignedPreKey.PublicKey must not be empty or placeholder.");
        }

        if (SignalKeyMaterialValidator.IsPlaceholder(request.SignedPreKey.Signature))
        {
            _logger.LogWarning("RegisterDevice rejected for userId={UserId} deviceId={DeviceId}: SignedPreKey.Signature is placeholder/empty.", userId, request.DeviceId);
            throw new ArgumentException("SignedPreKey.Signature must not be empty or placeholder.");
        }

        if (_signalOptions.StrictKeyValidation)
        {
            if (!SignalKeyMaterialValidator.IsLikelyPublicKeyBase64(request.IdentityPublicKey))
                throw new ArgumentException("IdentityPublicKey must be valid base64 key material.");
            if (!SignalKeyMaterialValidator.IsLikelyPublicKeyBase64(request.SignedPreKey.PublicKey))
                throw new ArgumentException("SignedPreKey.PublicKey must be valid base64 key material.");
            if (!SignalKeyMaterialValidator.IsLikelyPrivateKeyBase64(request.SignedPreKey.PrivateKey))
                throw new ArgumentException("SignedPreKey.PrivateKey must be valid base64 key material when provided.");
            if (!SignalKeyMaterialValidator.IsLikelySignatureBase64(request.SignedPreKey.Signature))
                throw new ArgumentException("SignedPreKey.Signature must be valid base64 signature material.");
        }

        ValidatePreKeys(userId, request.DeviceId, request.PreKeys, _signalOptions.MinimumPreKeysOnRegister);
    }

    private void ValidatePreKeys(Guid userId, int deviceId, IList<PreKeyRequest>? preKeys, int minRequired)
    {
        var requiredCount = Math.Max(0, minRequired);
        if (preKeys is null || preKeys.Count < requiredCount)
        {
            _logger.LogWarning("Register/PreKey update rejected for userId={UserId} deviceId={DeviceId}: PreKey count below minimum ({Minimum}).", userId, deviceId, minRequired);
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
            if (SignalKeyMaterialValidator.IsPlaceholder(pk.PublicKey))
                throw new ArgumentException($"PreKey {pk.KeyId}.PublicKey must not be empty or placeholder.");
            if (_signalOptions.StrictKeyValidation && !SignalKeyMaterialValidator.IsLikelyPublicKeyBase64(pk.PublicKey))
                throw new ArgumentException($"PreKey {pk.KeyId}.PublicKey must be valid base64 key material.");
        }
    }

    public async Task<RegisterDeviceResponse> RegisterDeviceAsync(Guid userId, RegisterDeviceRequest request, CancellationToken cancellationToken = default)
    {
        ValidateRegisterRequest(userId, request);

        var serverConfig = await _dbContext.ServerConfigs
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        Guid? serverUserId = null;
        if (serverConfig != null)
        {
            serverUserId = await _dbContext.Devices
                .AsNoTracking()
                .Where(d => d.DeviceId == serverConfig.ServerDeviceId)
                .Select(d => (Guid?)d.UserId)
                .FirstOrDefaultAsync(cancellationToken);
        }

        // All changes in one transaction, so that a device never has only half of its new keys.
        await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            var existingDevice = await _dbContext.Devices
                .Where(d => d.UserId == userId && d.DeviceId == request.DeviceId)
                .FirstOrDefaultAsync(cancellationToken);

            if (existingDevice != null)
            {
                var keyMaterialChanged = existingDevice.IdentityPublicKey != request.IdentityPublicKey
                                         || existingDevice.SignedPreKeyId != request.SignedPreKey.KeyId
                                         || existingDevice.SignedPreKeyPublic != request.SignedPreKey.PublicKey
                                         || existingDevice.SignedPreKeySignature != request.SignedPreKey.Signature;

                if (keyMaterialChanged)
                {
                    // New keys make the old sessions invalid.
                    await _dbContext.Sessions
                        .Where(s => s.LocalDeviceId == existingDevice.Id)
                        .ExecuteDeleteAsync(cancellationToken);

                    await _dbContext.Sessions
                        .Where(s => s.RemoteUserId == userId && s.RemoteDeviceId == existingDevice.DeviceId)
                        .ExecuteDeleteAsync(cancellationToken);
                }

                existingDevice.IdentityPublicKey = request.IdentityPublicKey;
                existingDevice.RegistrationId = request.RegistrationId;
                existingDevice.SignedPreKeyId = request.SignedPreKey.KeyId;
                existingDevice.SignedPreKeyPublic = request.SignedPreKey.PublicKey;
                existingDevice.SignedPreKeySignature = request.SignedPreKey.Signature;
                existingDevice.SignedPreKeyPrivate = request.SignedPreKey.PrivateKey;
                existingDevice.SignedPreKeyCreatedAt = DateTimeOffset.UtcNow;
                existingDevice.DeviceName = request.DeviceName;
                existingDevice.LastActivityAt = DateTimeOffset.UtcNow;
                existingDevice.IsActive = true;

                await _dbContext.PreKeys
                    .Where(p => p.DeviceEntityId == existingDevice.Id)
                    .ExecuteDeleteAsync(cancellationToken);

                var newPreKeys = request.PreKeys.Select(pk => new PreKeyEntity
                {
                    Id = Guid.NewGuid(),
                    DeviceEntityId = existingDevice.Id,
                    PreKeyId = pk.KeyId,
                    PublicKey = pk.PublicKey,
                    IsUsed = false,
                    UploadedAt = DateTimeOffset.UtcNow
                }).ToList();
                if (newPreKeys.Count > 0)
                    await _dbContext.PreKeys.AddRangeAsync(newPreKeys, cancellationToken);

                await _dbContext.SaveChangesAsync(cancellationToken);

                await tx.CommitAsync(cancellationToken);

                return new RegisterDeviceResponse
                {
                    Id = existingDevice.Id,
                    DeviceId = existingDevice.DeviceId,
                    PreKeysStored = newPreKeys.Count,
                    RegisteredAt = existingDevice.CreatedAt,
                    ServerUserId = serverUserId,
                    ServerDeviceId = serverConfig?.ServerDeviceId,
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
            await _dbContext.Devices.AddAsync(device, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);

            return new RegisterDeviceResponse
            {
                Id = device.Id,
                DeviceId = device.DeviceId,
                PreKeysStored = preKeys.Count,
                RegisteredAt = device.CreatedAt,
                ServerUserId = serverUserId,
                ServerDeviceId = serverConfig?.ServerDeviceId,
            };
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }
    public async Task<bool> DeleteDeviceAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken = default)
    {
        await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            var device = await _dbContext.Devices
                .Where(d => d.Id == deviceId && d.UserId == userId)
                .Select(d => new { d.Id, d.UserId, d.DeviceId })
                .FirstOrDefaultAsync(cancellationToken);
            if (device == null) return false;

            await _dbContext.Sessions
                .Where(s => s.LocalDeviceId == device.Id)
                .ExecuteDeleteAsync(cancellationToken);

            await _dbContext.Sessions
                .Where(s => s.RemoteUserId == device.UserId && s.RemoteDeviceId == device.DeviceId)
                .ExecuteDeleteAsync(cancellationToken);

            await _dbContext.PreKeys
                .Where(p => p.DeviceEntityId == device.Id)
                .ExecuteDeleteAsync(cancellationToken);

            await _dbContext.Devices
                .Where(d => d.Id == device.Id)
                .ExecuteDeleteAsync(cancellationToken);

            await tx.CommitAsync(cancellationToken);
            return true;
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }
    public async Task<IList<DeviceSummary>> GetUserDevicesAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.Devices.Where(d => d.UserId == userId)
            .Select(d => new DeviceSummary
            {
                Id = d.Id, DeviceId = d.DeviceId, DeviceName = d.DeviceName,
                RegisteredAt = d.CreatedAt, LastActivityAt = d.LastActivityAt,
                IsActive = d.IsActive, AvailablePreKeys = d.PreKeys.Count(p => !p.IsUsed)
            }).ToListAsync(cancellationToken);
    }
    public async Task<PreKeyBundleResponse?> GetPreKeyBundleAsync(Guid userId, int? deviceId = null, CancellationToken cancellationToken = default)
    {
        var query = _dbContext.Devices
            .Where(d => d.UserId == userId && d.IsActive);
        if (deviceId.HasValue) query = query.Where(d => d.DeviceId == deviceId.Value);
        var device = await query.FirstOrDefaultAsync(cancellationToken);
        if (device == null) return null;
        // Takes one unused key. The row lock prevents that two requests get the same one.
        await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        PreKeyEntity? preKey = null;
        try
        {
            var sql = $"SELECT * FROM \"PreKeys\" WHERE \"DeviceEntityId\" = {{0}} AND \"IsUsed\" = false ORDER BY \"PreKeyId\" LIMIT 1 FOR UPDATE SKIP LOCKED";
            preKey = await _dbContext.PreKeys.FromSqlRaw(sql, device.Id).AsTracking().FirstOrDefaultAsync(cancellationToken);

            if (preKey != null)
            {
                preKey.IsUsed = true;
                preKey.UsedAt = DateTimeOffset.UtcNow;
                await _dbContext.SaveChangesAsync(cancellationToken);
            }

            await tx.CommitAsync(cancellationToken);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken);
            throw;
        }

        return new PreKeyBundleResponse
        {
            UserId = device.UserId, DeviceId = device.DeviceId, RegistrationId = device.RegistrationId,
            IdentityPublicKey = device.IdentityPublicKey, SignedPreKeyId = device.SignedPreKeyId,
            SignedPreKeyPublic = device.SignedPreKeyPublic, SignedPreKeySignature = device.SignedPreKeySignature,
            PreKeyId = preKey?.PreKeyId, PreKeyPublic = preKey?.PublicKey
        };
    }
    public async Task<int> ReplenishPreKeysAsync(Guid userId, ReplenishPreKeysRequest request, CancellationToken cancellationToken = default)
    {
        var device = await _dbContext.Devices
        .FirstOrDefaultAsync(d => d.Id == request.DeviceId && d.UserId == userId, cancellationToken);

        if (device == null)
            throw new InvalidOperationException("Device not found");

        ValidatePreKeys(userId, device.DeviceId, request.PreKeys, 1);

        var existingKeyIds = await _dbContext.PreKeys
            .Where(p => p.DeviceEntityId == device.Id)
            .Select(p => p.PreKeyId)
            .ToListAsync(cancellationToken);

        var existingKeyIdSet = existingKeyIds.ToHashSet();

        var newPreKeys = request.PreKeys
            .Where(pk => !existingKeyIdSet.Contains(pk.KeyId))
            .Select(pk => new PreKeyEntity
            {
                Id = Guid.NewGuid(),
                DeviceEntityId = device.Id,
                PreKeyId = pk.KeyId,
                PublicKey = pk.PublicKey,
                IsUsed = false,
                UploadedAt = DateTimeOffset.UtcNow
            })
            .ToList();

        if (newPreKeys.Count > 0)
        {
            await _dbContext.PreKeys.AddRangeAsync(newPreKeys, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        return newPreKeys.Count;
    }
    
    public async Task UpdateDeviceActivityAsync(Guid deviceId, CancellationToken cancellationToken = default)
    {
        await _dbContext.Devices.Where(d => d.Id == deviceId).ExecuteUpdateAsync(s => s.SetProperty(d => d.LastActivityAt, DateTimeOffset.UtcNow), cancellationToken);
    }
    public async Task<int> GetAvailablePreKeyCountAsync(Guid deviceId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.PreKeys.CountAsync(p => p.DeviceEntityId == deviceId && !p.IsUsed, cancellationToken);
    }
    // Devices that were not registered or used since the cutoff date, never the device of the server.
    // LastActivityAt only changes on registration, so the usage is read from the sessions. They are matched by the
    // device id only, because the user id in a session comes from the client.
    internal static IQueryable<DeviceEntity> FindInactiveDevices(ApplicationDbContext dbContext, DateTimeOffset cutoffDate)
    {
        return dbContext.Devices
            .Where(d => d.LastActivityAt < cutoffDate)
            .Where(d => !dbContext.ServerConfigs.Any(c => c.ServerDeviceId == d.DeviceId))
            .Where(d => !dbContext.Sessions.Any(s => s.RemoteDeviceId == d.DeviceId && s.LastUsedAt >= cutoffDate));
    }

    public async Task<int> CleanupInactiveDevicesAsync(int retentionDays, CancellationToken cancellationToken = default)
    {
        var cutoffDate = DateTimeOffset.UtcNow.AddDays(-retentionDays);
        var inactiveDevices = await FindInactiveDevices(_dbContext, cutoffDate)
            .Select(d => new { d.Id, d.UserId, d.DeviceId })
            .ToListAsync(cancellationToken);
        if (inactiveDevices.Count == 0) return 0;

        await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            foreach (var device in inactiveDevices)
            {
                await _dbContext.Sessions
                    .Where(s => s.LocalDeviceId == device.Id)
                    .ExecuteDeleteAsync(cancellationToken);

                await _dbContext.Sessions
                    .Where(s => s.RemoteUserId == device.UserId && s.RemoteDeviceId == device.DeviceId)
                    .ExecuteDeleteAsync(cancellationToken);

                await _dbContext.PreKeys
                    .Where(p => p.DeviceEntityId == device.Id)
                    .ExecuteDeleteAsync(cancellationToken);

                await _dbContext.Devices
                    .Where(d => d.Id == device.Id)
                    .ExecuteDeleteAsync(cancellationToken);
            }

            await tx.CommitAsync(cancellationToken);
            return inactiveDevices.Count;
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }
    public async Task<(string? PublicKey, string? PrivateKey)> GetIdentityKeyAsync(Guid deviceEntityId, CancellationToken cancellationToken = default)
    {
        var device = await _dbContext.Devices
            .Where(d => d.Id == deviceEntityId)
            .Select(d => new { d.IdentityPublicKey, d.IdentityPrivateKey })
            .FirstOrDefaultAsync(cancellationToken);
        return device is null ? (null, null) : (device.IdentityPublicKey, device.IdentityPrivateKey);
    }

    public async Task<(string? PublicKey, string? PrivateKey)> GetSignedPreKeyAsync(Guid deviceEntityId, CancellationToken cancellationToken = default)
    {
        var device = await _dbContext.Devices
            .Where(d => d.Id == deviceEntityId)
            .Select(d => new { d.SignedPreKeyPublic, d.SignedPreKeyPrivate })
            .FirstOrDefaultAsync(cancellationToken);
        return device is null ? (null, null) : (device.SignedPreKeyPublic, device.SignedPreKeyPrivate);
    }

    // Also finds used keys, because they are needed for decryption.
    public async Task<string?> GetPreKeyPublicAsync(Guid deviceEntityId, int preKeyId, CancellationToken cancellationToken = default)
    {
        var preKey = await _dbContext.PreKeys
            .Where(p => p.DeviceEntityId == deviceEntityId && p.PreKeyId == preKeyId)
            .Select(p => p.PublicKey)
            .FirstOrDefaultAsync(cancellationToken);
        return preKey;
    }

    // Only for devices of the server
    public async Task<string?> GetPreKeyPrivateKeyAsync(Guid deviceEntityId, int preKeyId, CancellationToken cancellationToken = default)
    {
        var preKey = await _dbContext.PreKeys
            .Where(p => p.DeviceEntityId == deviceEntityId && p.PreKeyId == preKeyId)
            .Select(p => p.PrivateKey)
            .FirstOrDefaultAsync(cancellationToken);
        return preKey;
    }

    // Creates a Curve25519 key pair for Signal, as Base64.
    public (string PublicKeyBase64, string PrivateKeyBase64) GenerateKeyPair()
    {
        var keyPair = Curve.generateKeyPair();
        var publicKeyBytes = keyPair.getPublicKey().serialize();
        var privateKeyBytes = keyPair.getPrivateKey().serialize();
        return (Convert.ToBase64String(publicKeyBytes), Convert.ToBase64String(privateKeyBytes));
    }

    // Creates several one-time keys for Signal, as Base64.
    public List<(int KeyId, string PublicKey, string PrivateKey)> GenerateOneTimePreKeys(int count)
    {
        if (count <= 0) return [];

        var startId = KeyHelper.getRandomSequence((uint)int.MaxValue - (uint)Math.Min(count, int.MaxValue / 2));
        if (startId == 0) startId = 1;

        var preKeys = KeyHelper.generatePreKeys(startId, (uint)count);
        return preKeys
            .Select(record =>
            {
                var id = checked((int)record.getId());
                var publicKey = record.getKeyPair().getPublicKey().serialize();
                var privateKey = record.getKeyPair().getPrivateKey().serialize();
                return (id, Convert.ToBase64String(publicKey), Convert.ToBase64String(privateKey));
            })
            .ToList();
    }
}

