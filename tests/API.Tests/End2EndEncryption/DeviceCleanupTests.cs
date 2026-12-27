using API.Data.Encryption;
using API.Services.Encryption;
using Microsoft.EntityFrameworkCore;

namespace API.Tests.End2EndEncryption;

public class DeviceCleanupTests : IDisposable
{
    private const int ServerDeviceId = 100;
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static readonly DateTimeOffset Cutoff = Now.AddDays(-90);
    private readonly DeviceEntity _server = Device(ServerDeviceId, registeredDaysAgo: 200);
    private readonly ApplicationDbContext _db = new(
        new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    public DeviceCleanupTests()
    {
        _db.ServerConfigs.Add(new ServerConfig { Id = Guid.NewGuid(), ServerDeviceId = ServerDeviceId, CreatedAt = Now });
        _db.Devices.Add(_server);
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task ServerDevice_IsNeverInactive()
    {
        Assert.Empty(await FindInactiveDeviceIds());
    }

    [Fact]
    public async Task DeviceRegisteredRecently_IsKept()
    {
        _db.Devices.Add(Device(1, registeredDaysAgo: 5));

        Assert.Empty(await FindInactiveDeviceIds());
    }

    [Fact]
    public async Task DeviceRegisteredLongAgo_ButUsedRecently_IsKept()
    {
        _db.Devices.Add(Device(1, registeredDaysAgo: 200));
        _db.Sessions.Add(Session(1, usedDaysAgo: 5));

        Assert.Empty(await FindInactiveDeviceIds());
    }

    [Fact]
    public async Task DeviceNotUsedForLong_IsInactive()
    {
        _db.Devices.Add(Device(1, registeredDaysAgo: 200));
        _db.Devices.Add(Device(2, registeredDaysAgo: 200));
        _db.Sessions.Add(Session(1, usedDaysAgo: 120));
        _db.Sessions.Add(Session(2, usedDaysAgo: 5));

        Assert.Equal([1], await FindInactiveDeviceIds());
    }

    [Fact]
    public async Task DeviceWithoutSession_RegisteredLongAgo_IsInactive()
    {
        _db.Devices.Add(Device(1, registeredDaysAgo: 200));

        Assert.Equal([1], await FindInactiveDeviceIds());
    }

    private async Task<List<int>> FindInactiveDeviceIds()
    {
        await _db.SaveChangesAsync();
        return await DeviceService.FindInactiveDevices(_db, Cutoff).Select(d => d.DeviceId).ToListAsync();
    }

    private SessionEntity Session(int remoteDeviceId, int usedDaysAgo) => new()
    {
        Id = Guid.NewGuid(),
        LocalDeviceId = _server.Id,
        RemoteUserId = Guid.NewGuid(),
        RemoteDeviceId = remoteDeviceId,
        SessionRecord = "session",
        LastUsedAt = Now.AddDays(-usedDaysAgo)
    };

    private static DeviceEntity Device(int deviceId, int registeredDaysAgo) => new()
    {
        Id = Guid.NewGuid(),
        UserId = Guid.NewGuid(),
        DeviceId = deviceId,
        IdentityPublicKey = "identity",
        SignedPreKeyPublic = "signed",
        SignedPreKeySignature = "signature",
        LastActivityAt = Now.AddDays(-registeredDaysAgo)
    };
}
