using System.Security.Cryptography;
using System.Text;
using API.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace API.Services.Sharing;

public sealed record CreatedShare(
    Guid Id,
    string ShortId,
    string Kennung,
    string Code,
    string Link,
    DateTimeOffset ExpiresAt,
    int MaxDownloads);

public sealed record ShareSummary(
    Guid Id,
    string Kennung,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    int MaxDownloads,
    int DownloadCount);

public sealed record ShareMeta(byte[] Salt, int Iterations);

public enum DownloadStatus
{
    Ok,
    // The caller must not see the reason.
    NotAvailable,
    RateLimited,
    StorageError,
}

public sealed record DownloadResult(DownloadStatus Status, byte[]? Content = null, int RemainingDownloads = 0,
    DateTimeOffset? ExpiresAt = null);

public enum CreateShareStatus
{
    Created,
    Disabled,
    TooManyActiveShares,
}

public sealed record CreateShareResult(CreateShareStatus Status, CreatedShare? Share = null);

// Creates, returns and deletes shares. The code and the keys are never logged or stored.
public sealed class ProtocolShareService
{
    private const int MaxClaimRetries = 3;

    // Used if no HmacSecret is set. It changes with every start.
    private static readonly byte[] ProcessSecret = RandomNumberGenerator.GetBytes(32);

    private readonly ApplicationDbContext _db;
    private readonly IShareObjectStore _store;
    private readonly ProtocolSharingOptions _options;
    private readonly ShareAttemptGuard _guard;
    private readonly TimeProvider _time;
    private readonly ILogger<ProtocolShareService> _logger;
    private readonly byte[] _secret;

    public ProtocolShareService(ApplicationDbContext db, IShareObjectStore store, IOptions<ProtocolSharingOptions> options,
        ShareAttemptGuard guard, TimeProvider time, ILogger<ProtocolShareService> logger)
    {
        _db = db;
        _store = store;
        _options = options.Value;
        _guard = guard;
        _time = time;
        _logger = logger;
        _secret = string.IsNullOrEmpty(_options.HmacSecret) ? ProcessSecret : Encoding.UTF8.GetBytes(_options.HmacSecret);
    }

    public bool IsEnabled => _options.IsUsable;

    public string KennungFor(string shortId) => $"{_options.InstanceId}-{shortId}";

    public async Task<CreateShareResult> CreateAsync(string protocolId, Guid actorUserId, byte[] pdf,
        CancellationToken ct)
    {
        if (!_options.IsUsable)
            return new CreateShareResult(CreateShareStatus.Disabled);

        var now = _time.GetUtcNow();
        var activeCount = await _db.ProtocolShares.CountAsync(s =>
            s.ProtocolId == protocolId && s.RevokedAt == null && s.ExpiresAt > now && s.DownloadCount < s.MaxDownloads, ct);
        if (activeCount >= _options.MaxActiveSharesPerProtocol)
            return new CreateShareResult(CreateShareStatus.TooManyActiveShares);

        var shortId = await NewUniqueShortIdAsync(ct);
        var code = ProtocolShareCrypto.GenerateRandomString(_options.EffectiveCodeLength);
        var salt = RandomNumberGenerator.GetBytes(ProtocolShareCrypto.SaltSize);
        var (key, verifier) = ProtocolShareCrypto.DeriveKeys(code, salt, _options.Pbkdf2Iterations);

        byte[] ciphertext;
        try
        {
            ciphertext = ProtocolShareCrypto.Encrypt(pdf, key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }

        var share = new ProtocolShare
        {
            Id = Guid.NewGuid(),
            ShortId = shortId,
            ProtocolId = protocolId,
            CreatedByUserId = actorUserId,
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(_options.ValidityMinutes),
            MaxDownloads = _options.MaxDownloads,
            Salt = salt,
            Pbkdf2Iterations = _options.Pbkdf2Iterations,
            VerifierHash = ProtocolShareCrypto.HashVerifier(verifier),
            ObjectKey = ObjectKeyFor(shortId),
        };
        CryptographicOperations.ZeroMemory(verifier);

        await PutObjectAsync(share.ObjectKey, ciphertext, ct);
        try
        {
            _db.ProtocolShares.Add(share);
            AddLog(share.ShortId, share.Id, actorUserId, ShareAccessOutcome.Created, null, null);
            await _db.SaveChangesAsync(ct);
        }
        catch
        {
            await TryDeleteObjectAsync(share.ObjectKey);
            throw;
        }

        _logger.LogInformation("share.created {ShareId} for protocol {ProtocolId} expiring {ExpiresAt}", share.Id,
            protocolId, share.ExpiresAt);

        var kennung = KennungFor(shortId);
        var link = $"{_options.ShortLinkBaseUrl.TrimEnd('/')}/s/{kennung}";
        return new CreateShareResult(CreateShareStatus.Created,
            new CreatedShare(share.Id, shortId, kennung, code, link, share.ExpiresAt, share.MaxDownloads));
    }

    public async Task<IReadOnlyList<ShareSummary>> ListActiveAsync(string protocolId, CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        var shares = await _db.ProtocolShares.AsNoTracking()
            .Where(s => s.ProtocolId == protocolId && s.RevokedAt == null && s.ExpiresAt > now &&
                        s.DownloadCount < s.MaxDownloads)
            .OrderByDescending(s => s.CreatedAt)
            .ToListAsync(ct);
        return shares.Select(s => new ShareSummary(s.Id, KennungFor(s.ShortId), s.CreatedAt, s.ExpiresAt,
            s.MaxDownloads, s.DownloadCount)).ToList();
    }

    // False if there is no such active share
    public async Task<bool> RevokeAsync(string protocolId, Guid shareId, Guid actorUserId, CancellationToken ct)
    {
        var share = await _db.ProtocolShares.FirstOrDefaultAsync(s => s.Id == shareId && s.ProtocolId == protocolId, ct);
        if (share is null || share.RevokedAt is not null)
            return false;

        share.RevokedAt = _time.GetUtcNow();
        AddLog(share.ShortId, share.Id, actorUserId, ShareAccessOutcome.Revoked, null, null);
        await _db.SaveChangesAsync(ct);
        await TryDeleteObjectAsync(share.ObjectKey);
        _logger.LogInformation("share.revoked {ShareId}", share.Id);
        return true;
    }

    // For example, if the protocol was deleted or opened again.
    public async Task<int> RevokeAllForProtocolAsync(string protocolId, Guid? actorUserId, CancellationToken ct)
    {
        var shares = await _db.ProtocolShares.Where(s => s.ProtocolId == protocolId && s.RevokedAt == null).ToListAsync(ct);
        if (shares.Count == 0)
            return 0;

        var now = _time.GetUtcNow();
        foreach (var share in shares)
        {
            share.RevokedAt = now;
            AddLog(share.ShortId, share.Id, actorUserId, ShareAccessOutcome.Revoked, null, null);
        }

        await _db.SaveChangesAsync(ct);
        foreach (var share in shares)
            await TryDeleteObjectAsync(share.ObjectKey);
        return shares.Count;
    }

    // Returns a fake salt if the share is not available, so that nobody can find out which ids exist.
    public async Task<ShareMeta> GetMetaAsync(string? shortId, CancellationToken ct)
    {
        var normalized = NormalizeShortId(shortId);
        if (normalized is not null)
        {
            var share = await _db.ProtocolShares.AsNoTracking().FirstOrDefaultAsync(s => s.ShortId == normalized, ct);
            if (share is not null && share.IsActive(_time.GetUtcNow()))
                return new ShareMeta(share.Salt, share.Pbkdf2Iterations);
        }

        return new ShareMeta(FakeSalt(normalized ?? shortId ?? string.Empty), _options.Pbkdf2Iterations);
    }

    public async Task<DownloadResult> DownloadAsync(string? shortId, string? verifierBase64, string? clientIp,
        string? userAgent, CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        var normalized = NormalizeShortId(shortId);
        var guardKey = normalized ?? "invalid";

        if (_guard.IsLocked(guardKey, now))
        {
            _logger.LogWarning("share.download.ratelimited {ShortId}", guardKey);
            return new DownloadResult(DownloadStatus.RateLimited);
        }

        var share = normalized is null
            ? null
            : await _db.ProtocolShares.FirstOrDefaultAsync(s => s.ShortId == normalized, ct);

        // Always compares something, so that the response time does not show whether the id exists.
        var provided = TryDecodeVerifier(verifierBase64);
        var providedHash = provided is null ? new byte[32] : ProtocolShareCrypto.HashVerifier(provided);
        var expectedHash = share?.VerifierHash ?? new byte[32];
        var codeOk = CryptographicOperations.FixedTimeEquals(providedHash, expectedHash) && provided is not null &&
                     share is not null;

        if (!codeOk)
        {
            var locked = _guard.RegisterFailure(guardKey, _options.MaxFailedAttempts,
                TimeSpan.FromSeconds(_options.LockoutSeconds), now);
            _logger.LogWarning("share.download.rejected {ShortId} known={Known} locked={Locked}", guardKey,
                share is not null, locked);
            if (share is not null)
            {
                AddLog(share.ShortId, share.Id, null, locked ? ShareAccessOutcome.RateLimited : ShareAccessOutcome.CodeRejected,
                    clientIp, userAgent);
                await _db.SaveChangesAsync(ct);
            }

            return new DownloadResult(DownloadStatus.NotAvailable);
        }

        // The caller knows the code, so the reason can be logged.
        var inactiveReason = InactiveReason(share!, now);
        if (inactiveReason is { } reason)
        {
            AddLog(share!.ShortId, share.Id, null, reason, clientIp, userAgent);
            await _db.SaveChangesAsync(ct);
            return new DownloadResult(DownloadStatus.NotAvailable);
        }

        var content = await TryGetObjectAsync(share!.ObjectKey, ct);
        if (content is null)
        {
            AddLog(share.ShortId, share.Id, null, ShareAccessOutcome.StorageError, clientIp, userAgent);
            await _db.SaveChangesAsync(ct);
            return new DownloadResult(DownloadStatus.StorageError);
        }

        for (var attempt = 0; attempt < MaxClaimRetries; attempt++)
        {
            share.DownloadCount++;
            AddLog(share.ShortId, share.Id, null, ShareAccessOutcome.DownloadSucceeded, clientIp, userAgent);
            try
            {
                await _db.SaveChangesAsync(ct);
                _guard.Reset(guardKey);
                _logger.LogInformation("share.download.succeeded {ShareId} count={Count}/{Max}", share.Id,
                    share.DownloadCount, share.MaxDownloads);
                return new DownloadResult(DownloadStatus.Ok, content, share.MaxDownloads - share.DownloadCount,
                    share.ExpiresAt);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another download was faster, so check the limit again.
                foreach (var entry in _db.ChangeTracker.Entries().Where(e => e.State != EntityState.Unchanged).ToList())
                    entry.State = EntityState.Detached;
                share = await _db.ProtocolShares.FirstOrDefaultAsync(s => s.ShortId == normalized, ct);
                if (share is null || !share.IsActive(_time.GetUtcNow()))
                    return new DownloadResult(DownloadStatus.NotAvailable);
            }
        }

        return new DownloadResult(DownloadStatus.NotAvailable);
    }

    // Deletes ended shares with their files and old log entries. Returns the number of deleted shares.
    public async Task<int> CleanupAsync(CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        var dead = await _db.ProtocolShares
            .Where(s => s.ExpiresAt <= now || s.RevokedAt != null || s.DownloadCount >= s.MaxDownloads)
            .ToListAsync(ct);

        // The row is kept until its file is deleted. The next run tries again.
        var removable = new List<ProtocolShare>();
        foreach (var share in dead)
        {
            if (await TryDeleteObjectAsync(share.ObjectKey))
                removable.Add(share);
        }

        if (removable.Count > 0)
            _db.ProtocolShares.RemoveRange(removable);

        var cutoff = now.AddDays(-Math.Max(1, _options.AuditRetentionDays));
        var oldLogs = await _db.ShareAccessLogs.Where(l => l.OccurredAt < cutoff).Take(5000).ToListAsync(ct);
        if (oldLogs.Count > 0)
            _db.ShareAccessLogs.RemoveRange(oldLogs);

        if (removable.Count > 0 || oldLogs.Count > 0)
            await _db.SaveChangesAsync(ct);

        if (removable.Count > 0)
            _logger.LogInformation("share.cleanup removed {Count} shares, {Logs} audit rows", removable.Count,
                oldLogs.Count);
        return removable.Count;
    }

    private string ObjectKeyFor(string shortId) => $"{_options.ObjectPrefix}{shortId}.bin";

    private static ShareAccessOutcome? InactiveReason(ProtocolShare share, DateTimeOffset now)
    {
        if (share.RevokedAt is not null) return ShareAccessOutcome.RevokedShare;
        if (share.ExpiresAt <= now) return ShareAccessOutcome.Expired;
        if (share.DownloadCount >= share.MaxDownloads) return ShareAccessOutcome.LimitReached;
        return null;
    }

    private string? NormalizeShortId(string? shortId)
    {
        var normalized = ProtocolShareCrypto.NormalizeCode(shortId);
        return normalized is not null && normalized.Length == _options.ShortIdLength ? normalized : null;
    }

    private static byte[]? TryDecodeVerifier(string? base64)
    {
        if (string.IsNullOrEmpty(base64) || base64.Length > 128)
            return null;
        try
        {
            var bytes = Convert.FromBase64String(base64);
            return bytes.Length == ProtocolShareCrypto.KeySize ? bytes : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private byte[] FakeSalt(string shortId)
        => HMACSHA256.HashData(_secret, Encoding.UTF8.GetBytes("fake-salt:" + shortId.ToUpperInvariant()))
            [..ProtocolShareCrypto.SaltSize];

    private string? HashIp(string? ip)
        => string.IsNullOrEmpty(ip)
            ? null
            : Convert.ToHexString(HMACSHA256.HashData(_secret, Encoding.UTF8.GetBytes("ip:" + ip)))[..32];

    private void AddLog(string shortId, Guid? shareId, Guid? actor, ShareAccessOutcome outcome, string? ip, string? userAgent)
    {
        _db.ShareAccessLogs.Add(new ShareAccessLog
        {
            OccurredAt = _time.GetUtcNow(),
            ShortId = shortId,
            ShareId = shareId,
            ActorUserId = actor,
            Outcome = outcome,
            IpHash = HashIp(ip),
            UserAgent = userAgent is { Length: > 200 } ? userAgent[..200] : userAgent,
        });
    }

    private async Task<string> NewUniqueShortIdAsync(CancellationToken ct)
    {
        for (var i = 0; i < 10; i++)
        {
            var candidate = ProtocolShareCrypto.GenerateRandomString(_options.ShortIdLength);
            if (!await _db.ProtocolShares.AnyAsync(s => s.ShortId == candidate, ct))
                return candidate;
        }

        throw new InvalidOperationException("Could not allocate a unique share id.");
    }

    private Task PutObjectAsync(string key, byte[] content, CancellationToken ct) => _store.PutAsync(key, content, ct);

    private Task<byte[]?> TryGetObjectAsync(string key, CancellationToken ct) => _store.GetAsync(key, ct);

    private Task<bool> TryDeleteObjectAsync(string key) => _store.DeleteAllVersionsAsync(key);
}
