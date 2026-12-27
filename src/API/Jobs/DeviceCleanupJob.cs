using API.Services.Encryption;
using Quartz;
namespace API.Jobs;
[DisallowConcurrentExecution]
public class DeviceCleanupJob : IJob
{
    private readonly IDeviceService _deviceService;
    private readonly ILogger<DeviceCleanupJob> _logger;
    private readonly IConfiguration _configuration;
    public DeviceCleanupJob(IDeviceService deviceService, ILogger<DeviceCleanupJob> logger, IConfiguration configuration)
    {
        _deviceService = deviceService;
        _logger = logger;
        _configuration = configuration;
    }
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Starting DeviceCleanupJob");
        try
        {
            var retentionDays = _configuration.GetValue<int?>("Encryption:DeviceRetentionDays") ?? _configuration.GetValue<int?>("DEVICE_RETENTION_DAYS") ?? 90;
            if (retentionDays <= 0) { _logger.LogWarning("Device retention days is {RetentionDays}, skipping", retentionDays); return; }
            var deletedCount = await _deviceService.CleanupInactiveDevicesAsync(retentionDays, cancellationToken);
            _logger.LogInformation("DeviceCleanupJob completed. Removed {DeletedCount} devices older than {RetentionDays} days", deletedCount, retentionDays);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DeviceCleanupJob failed");
            throw new JobExecutionException(ex) { RefireImmediately = false };
        }
    }
}
