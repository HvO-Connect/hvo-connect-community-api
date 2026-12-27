using Microsoft.EntityFrameworkCore;
using Quartz;
namespace API.Jobs;

// Deletes old error reports and their entries.
[DisallowConcurrentExecution]
public class ErrorReportCleanupJob : IJob
{
    private readonly ApplicationDbContext _dbContext;
    private readonly ILogger<ErrorReportCleanupJob> _logger;
    private readonly IConfiguration _configuration;
    public ErrorReportCleanupJob(ApplicationDbContext dbContext, ILogger<ErrorReportCleanupJob> logger, IConfiguration configuration)
    {
        _dbContext = dbContext;
        _logger = logger;
        _configuration = configuration;
    }
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        try
        {
            var retentionDays = _configuration.GetValue<int?>("ErrorReports:RetentionDays") ?? 90;
            if (retentionDays <= 0) { _logger.LogWarning("Error report retention days is {RetentionDays}, skipping", retentionDays); return; }
            var cutoff = DateTimeOffset.UtcNow.AddDays(-retentionDays);
            var deletedCount = await _dbContext.ErrorReports
                .Where(x => x.CreatedAt < cutoff)
                .ExecuteDeleteAsync(cancellationToken);
            _logger.LogInformation("ErrorReportCleanupJob completed. Removed {DeletedCount} reports older than {RetentionDays} days", deletedCount, retentionDays);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ErrorReportCleanupJob failed");
            throw new JobExecutionException(ex) { RefireImmediately = false };
        }
    }
}
