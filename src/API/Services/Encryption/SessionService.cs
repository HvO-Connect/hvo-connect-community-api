using API.Data.Encryption;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore.Storage;
namespace API.Services.Encryption;
public class SessionService : ISessionService
{
    private readonly ApplicationDbContext _dbContext;
    private readonly ILogger<SessionService> _logger;

    public SessionService(ApplicationDbContext dbContext, ILogger<SessionService> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task<SessionEntity?> GetSessionAsync(Guid localDeviceId, Guid remoteUserId, int remoteDeviceId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.Sessions.FirstOrDefaultAsync(s =>
            s.LocalDeviceId == localDeviceId && s.RemoteUserId == remoteUserId && s.RemoteDeviceId == remoteDeviceId && s.IsActive, cancellationToken);
    }

    public async Task<SessionEntity?> StoreSessionAsync(Guid localDeviceId, Guid remoteUserId, int remoteDeviceId, string sessionRecord, CancellationToken cancellationToken = default)
    {
        if (localDeviceId == Guid.Empty)
        {
            _logger.LogWarning("Skipping session store: localDeviceId is empty. remoteUserId={RemoteUserId}, remoteDeviceId={RemoteDeviceId}", remoteUserId, remoteDeviceId);
            return null;
        }
        var localDeviceExists = await _dbContext.Devices.AnyAsync(d => d.Id == localDeviceId, cancellationToken);
        if (!localDeviceExists)
        {
            _logger.LogWarning("Skipping session store: local device not found. localDeviceId={LocalDeviceId}", localDeviceId);
            return null;
        }

        // The database lock also works across several servers. Other databases only use the transaction.
        IDbContextTransaction? tx = null;
        try
        {
            tx = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

            // Fails if the database does not support the lock. Then it continues without it.
            try
            {
                var lockKey = ComputeAdvisoryLockKey(localDeviceId, remoteUserId, remoteDeviceId);
                await _dbContext.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock({0})", new object[] { lockKey }, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Advisory lock not acquired or not supported by the DB provider; continuing without it.");
            }

            // Loaded again inside the lock, because it may have changed.
            var existingSession = await _dbContext.Sessions.FirstOrDefaultAsync(s =>
                s.LocalDeviceId == localDeviceId && s.RemoteUserId == remoteUserId && s.RemoteDeviceId == remoteDeviceId, cancellationToken);

            var now = DateTimeOffset.UtcNow;
            if (existingSession != null)
            {
                existingSession.SessionRecord = sessionRecord;
                existingSession.Version = existingSession.Version + 1;
                existingSession.LastUsedAt = now;
                existingSession.UpdatedAt = now;
                existingSession.IsActive = true;
                await _dbContext.SaveChangesAsync(cancellationToken);
                await tx.CommitAsync(cancellationToken);
                return existingSession;
            }

            var session = new SessionEntity
            {
                Id = Guid.NewGuid(),
                LocalDeviceId = localDeviceId,
                RemoteUserId = remoteUserId,
                RemoteDeviceId = remoteDeviceId,
                SessionRecord = sessionRecord,
                Version = 1,
                IsActive = true,
                LastUsedAt = now,
                CreatedAt = now,
                UpdatedAt = now
            };
            await _dbContext.Sessions.AddAsync(session, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            _logger.LogInformation("Created new session {SessionId} (LocalDevice={LocalDeviceId}, RemoteUser={RemoteUserId}, RemoteDevice={RemoteDeviceId})", session.Id, localDeviceId, remoteUserId, remoteDeviceId);
            return session;
        }
        catch (Exception ex)
        {
            // The caller must know that the session was not saved.
            _logger.LogError(ex, "Failed to store session for LocalDevice={LocalDeviceId}, RemoteUser={RemoteUserId}, RemoteDevice={RemoteDeviceId}", localDeviceId, remoteUserId, remoteDeviceId);
            try { if (tx != null) await tx.RollbackAsync(cancellationToken); } catch { }
            throw;
        }
    }

    private static long ComputeAdvisoryLockKey(Guid localDeviceId, Guid remoteUserId, int remoteDeviceId)
    {
        using var sha = SHA256.Create();
        var input = localDeviceId.ToString("N") + ":" + remoteUserId.ToString("N") + ":" + remoteDeviceId.ToString();
        var hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(input));
        long key = BitConverter.ToInt64(hash, 0);
        return key;
    }

    public async Task<bool> DeleteSessionAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        var session = await _dbContext.Sessions.FindAsync(new object[] { sessionId }, cancellationToken);
        if (session == null) return false;
        _dbContext.Sessions.Remove(session);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<int> DeleteAllSessionsAsync(Guid deviceId, CancellationToken cancellationToken = default)
    {
        var sessions = await _dbContext.Sessions.Where(s => s.LocalDeviceId == deviceId).ToListAsync(cancellationToken);
        if (sessions.Count == 0) return 0;

        _dbContext.Sessions.RemoveRange(sessions);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return sessions.Count;
    }
}
