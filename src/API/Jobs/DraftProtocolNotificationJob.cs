using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Quartz;

namespace API.Jobs;

public class DraftProtocolNotificationJob : IJob
{
    private readonly IServiceProvider _provider;
    private readonly ILogger<DraftProtocolNotificationJob> _logger;

    public DraftProtocolNotificationJob(IServiceProvider provider, ILogger<DraftProtocolNotificationJob> logger)
    {
        _provider = provider;
        _logger = logger;
    }

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        using var scope = _provider.CreateScope();
        var notificationService = scope.ServiceProvider.GetService<API.Services.NotificationService>();
        if (notificationService is null)
        {
            _logger.LogWarning("NotificationService not registered; skipping DraftProtocolNotificationJob");
            return;
        }

        try
        {
            _logger.LogInformation("Running DraftProtocolNotificationJob");
            await notificationService.NotifyUsersWithTooManyDraftsAsync(3, cancellationToken);
            _logger.LogInformation("DraftProtocolNotificationJob completed");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DraftProtocolNotificationJob failed");
            throw;
        }
    }
}
