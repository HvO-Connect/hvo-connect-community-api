using API.Data.Encryption;
using API.Services.Encryption;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Moq;

namespace API.Tests.End2EndEncryption;

public class SessionServiceTests : IDisposable
{
    private readonly ApplicationDbContext _dbContext;
    private readonly Mock<ILogger<SessionService>> _mockLogger;
    private readonly SessionService _sessionService;
    private readonly Guid _localDeviceId = Guid.NewGuid();
    private readonly Guid _remoteUserId = Guid.NewGuid();
    private readonly int _remoteDeviceId = 123;

    public SessionServiceTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        _dbContext = new ApplicationDbContext(options);
        _mockLogger = new Mock<ILogger<SessionService>>();
        _sessionService = new SessionService(_dbContext, _mockLogger.Object);
    }

    public void Dispose()
    {
        _dbContext.Database.EnsureDeleted();
        _dbContext.Dispose();
    }

    private async Task CreateTestDeviceAsync(Guid deviceId)
    {
        var device = new DeviceEntity
        {
            Id = deviceId,
            UserId = Guid.NewGuid(),
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "test_identity_key",
            SignedPreKeyId = 1,
            SignedPreKeyPublic = "test_signed_prekey",
            SignedPreKeySignature = "test_signature",
            SignedPreKeyCreatedAt = DateTimeOffset.UtcNow,
            LastActivityAt = DateTimeOffset.UtcNow,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        _dbContext.Devices.Add(device);
        await _dbContext.SaveChangesAsync();
    }

    [Fact]
    public async Task StoreSessionAsync_NewSession_CreatesSessionSuccessfully()
    {
        await CreateTestDeviceAsync(_localDeviceId);
        var sessionRecord = "encrypted_session_record_data";

        var session = await _sessionService.StoreSessionAsync(_localDeviceId, _remoteUserId, _remoteDeviceId, sessionRecord);

        Assert.NotNull(session);
        Assert.NotEqual(Guid.Empty, session.Id);
        Assert.Equal(_localDeviceId, session.LocalDeviceId);
        Assert.Equal(_remoteUserId, session.RemoteUserId);
        Assert.Equal(_remoteDeviceId, session.RemoteDeviceId);
        Assert.Equal(sessionRecord, session.SessionRecord);
        Assert.Equal(1, session.Version);
        Assert.True(session.IsActive);
        Assert.True(session.LastUsedAt <= DateTimeOffset.UtcNow);

        var storedSession = await _dbContext.Sessions.FindAsync(session.Id);
        Assert.NotNull(storedSession);
        Assert.Equal(sessionRecord, storedSession.SessionRecord);
    }

    [Fact]
    public async Task StoreSessionAsync_ExistingSession_UpdatesSession()
    {
        await CreateTestDeviceAsync(_localDeviceId);

        var initialLastUsedAt = DateTimeOffset.UtcNow.AddDays(-5);
        var initialSession = new SessionEntity
        {
            Id = Guid.NewGuid(),
            LocalDeviceId = _localDeviceId,
            RemoteUserId = _remoteUserId,
            RemoteDeviceId = _remoteDeviceId,
            SessionRecord = "old_session_record",
            Version = 5,
            IsActive = false,
            LastUsedAt = initialLastUsedAt,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-10),
            UpdatedAt = DateTimeOffset.UtcNow.AddDays(-5)
        };

        _dbContext.Sessions.Add(initialSession);
        await _dbContext.SaveChangesAsync();

        var newSessionRecord = "updated_session_record_data";

        var updatedSession = await _sessionService.StoreSessionAsync(_localDeviceId, _remoteUserId, _remoteDeviceId, newSessionRecord);

        Assert.NotNull(updatedSession);
        Assert.Equal(initialSession.Id, updatedSession.Id);
        Assert.Equal(newSessionRecord, updatedSession.SessionRecord);
        Assert.Equal(6, updatedSession.Version);
        Assert.True(updatedSession.IsActive);
        Assert.True(updatedSession.LastUsedAt > initialLastUsedAt);
    }

    [Fact]
    public async Task StoreSessionAsync_EmptyLocalDeviceId_ReturnsNull()
    {
        var emptyDeviceId = Guid.Empty;
        var sessionRecord = "session_record";

        var session = await _sessionService.StoreSessionAsync(emptyDeviceId, _remoteUserId, _remoteDeviceId, sessionRecord);

        Assert.Null(session);

        var sessions = await _dbContext.Sessions.ToListAsync();
        Assert.Empty(sessions);
    }

    [Fact]
    public async Task StoreSessionAsync_NonExistentLocalDevice_ReturnsNull()
    {
        var nonExistentDeviceId = Guid.NewGuid();
        var sessionRecord = "session_record";

        var session = await _sessionService.StoreSessionAsync(nonExistentDeviceId, _remoteUserId, _remoteDeviceId, sessionRecord);

        Assert.Null(session);

        var sessions = await _dbContext.Sessions.ToListAsync();
        Assert.Empty(sessions);
    }

    [Fact]
    public async Task GetSessionAsync_ExistingActiveSession_ReturnsSession()
    {
        await CreateTestDeviceAsync(_localDeviceId);

        var existingSession = new SessionEntity
        {
            Id = Guid.NewGuid(),
            LocalDeviceId = _localDeviceId,
            RemoteUserId = _remoteUserId,
            RemoteDeviceId = _remoteDeviceId,
            SessionRecord = "session_record_data",
            Version = 1,
            IsActive = true,
            LastUsedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.Sessions.Add(existingSession);
        await _dbContext.SaveChangesAsync();

        var session = await _sessionService.GetSessionAsync(_localDeviceId, _remoteUserId, _remoteDeviceId);

        Assert.NotNull(session);
        Assert.Equal(existingSession.Id, session.Id);
        Assert.Equal(existingSession.SessionRecord, session.SessionRecord);
    }

    [Fact]
    public async Task GetSessionAsync_InactiveSession_ReturnsNull()
    {
        await CreateTestDeviceAsync(_localDeviceId);

        var inactiveSession = new SessionEntity
        {
            Id = Guid.NewGuid(),
            LocalDeviceId = _localDeviceId,
            RemoteUserId = _remoteUserId,
            RemoteDeviceId = _remoteDeviceId,
            SessionRecord = "session_record_data",
            Version = 1,
            IsActive = false,
            LastUsedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.Sessions.Add(inactiveSession);
        await _dbContext.SaveChangesAsync();

        var session = await _sessionService.GetSessionAsync(_localDeviceId, _remoteUserId, _remoteDeviceId);

        Assert.Null(session);
    }

    [Fact]
    public async Task GetSessionAsync_NonExistentSession_ReturnsNull()
    {
        await CreateTestDeviceAsync(_localDeviceId);

        var session = await _sessionService.GetSessionAsync(_localDeviceId, _remoteUserId, _remoteDeviceId);

        Assert.Null(session);
    }

    [Fact]
    public async Task GetSessionAsync_DifferentRemoteDevice_ReturnsNull()
    {
        await CreateTestDeviceAsync(_localDeviceId);

        var session1 = new SessionEntity
        {
            Id = Guid.NewGuid(),
            LocalDeviceId = _localDeviceId,
            RemoteUserId = _remoteUserId,
            RemoteDeviceId = 123,
            SessionRecord = "session_record_123",
            Version = 1,
            IsActive = true,
            LastUsedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.Sessions.Add(session1);
        await _dbContext.SaveChangesAsync();

        var session = await _sessionService.GetSessionAsync(_localDeviceId, _remoteUserId, remoteDeviceId: 456);

        Assert.Null(session);
    }

    [Fact]
    public async Task DeleteSessionAsync_ExistingSession_DeletesAndReturnsTrue()
    {
        await CreateTestDeviceAsync(_localDeviceId);

        var sessionToDelete = new SessionEntity
        {
            Id = Guid.NewGuid(),
            LocalDeviceId = _localDeviceId,
            RemoteUserId = _remoteUserId,
            RemoteDeviceId = _remoteDeviceId,
            SessionRecord = "session_record_data",
            Version = 1,
            IsActive = true,
            LastUsedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.Sessions.Add(sessionToDelete);
        await _dbContext.SaveChangesAsync();

        var result = await _sessionService.DeleteSessionAsync(sessionToDelete.Id);

        Assert.True(result);

        var deletedSession = await _dbContext.Sessions.FindAsync(sessionToDelete.Id);
        Assert.Null(deletedSession);
    }

    [Fact]
    public async Task DeleteSessionAsync_NonExistentSession_ReturnsFalse()
    {
        var nonExistentSessionId = Guid.NewGuid();

        var result = await _sessionService.DeleteSessionAsync(nonExistentSessionId);

        Assert.False(result);
    }

    [Fact]
    public async Task DeleteAllSessionsAsync_DeletesAllSessionsForDevice()
    {
        await CreateTestDeviceAsync(_localDeviceId);

        var session1 = new SessionEntity
        {
            Id = Guid.NewGuid(),
            LocalDeviceId = _localDeviceId,
            RemoteUserId = Guid.NewGuid(),
            RemoteDeviceId = 1,
            SessionRecord = "session1",
            Version = 1,
            IsActive = true,
            LastUsedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        var session2 = new SessionEntity
        {
            Id = Guid.NewGuid(),
            LocalDeviceId = _localDeviceId,
            RemoteUserId = Guid.NewGuid(),
            RemoteDeviceId = 2,
            SessionRecord = "session2",
            Version = 1,
            IsActive = true,
            LastUsedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        var otherDeviceId = Guid.NewGuid();
        await CreateTestDeviceAsync(otherDeviceId);

        var session3 = new SessionEntity
        {
            Id = Guid.NewGuid(),
            LocalDeviceId = otherDeviceId,
            RemoteUserId = Guid.NewGuid(),
            RemoteDeviceId = 3,
            SessionRecord = "session3",
            Version = 1,
            IsActive = true,
            LastUsedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.Sessions.AddRange(session1, session2, session3);
        await _dbContext.SaveChangesAsync();

        var deletedCount = await _sessionService.DeleteAllSessionsAsync(_localDeviceId);

        Assert.Equal(2, deletedCount);

        var remainingSessions = await _dbContext.Sessions.ToListAsync();
        Assert.Single(remainingSessions);
        Assert.Equal(session3.Id, remainingSessions[0].Id);
    }

    [Fact]
    public async Task DeleteAllSessionsAsync_NoSessions_ReturnsZero()
    {
        await CreateTestDeviceAsync(_localDeviceId);

        var deletedCount = await _sessionService.DeleteAllSessionsAsync(_localDeviceId);

        Assert.Equal(0, deletedCount);
    }

    [Fact]
    public async Task MultipleSessionsForSameRemoteUser_DifferentDevices_WorksCorrectly()
    {
        await CreateTestDeviceAsync(_localDeviceId);

        var session1 = await _sessionService.StoreSessionAsync(_localDeviceId, _remoteUserId, remoteDeviceId: 1, "session_device1");
        var session2 = await _sessionService.StoreSessionAsync(_localDeviceId, _remoteUserId, remoteDeviceId: 2, "session_device2");

        Assert.NotNull(session1);
        Assert.NotNull(session2);
        Assert.NotEqual(session1.Id, session2.Id);

        var retrievedSession1 = await _sessionService.GetSessionAsync(_localDeviceId, _remoteUserId, remoteDeviceId: 1);
        var retrievedSession2 = await _sessionService.GetSessionAsync(_localDeviceId, _remoteUserId, remoteDeviceId: 2);

        Assert.NotNull(retrievedSession1);
        Assert.NotNull(retrievedSession2);
        Assert.Equal("session_device1", retrievedSession1.SessionRecord);
        Assert.Equal("session_device2", retrievedSession2.SessionRecord);
    }
}

