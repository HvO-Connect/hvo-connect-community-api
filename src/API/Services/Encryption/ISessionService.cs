using API.Data.Encryption;
namespace API.Services.Encryption;
public interface ISessionService
{
    Task<SessionEntity?> GetSessionAsync(Guid localDeviceId, Guid remoteUserId, int remoteDeviceId, CancellationToken cancellationToken = default);
    Task<SessionEntity?> StoreSessionAsync(Guid localDeviceId, Guid remoteUserId, int remoteDeviceId, string sessionRecord, CancellationToken cancellationToken = default);
    Task<bool> DeleteSessionAsync(Guid sessionId, CancellationToken cancellationToken = default);
    Task<int> DeleteAllSessionsAsync(Guid deviceId, CancellationToken cancellationToken = default);
}
