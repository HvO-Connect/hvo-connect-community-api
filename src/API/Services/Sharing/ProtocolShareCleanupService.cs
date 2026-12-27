using Microsoft.Extensions.Options;

namespace API.Services.Sharing;

// Deletes old shares with their files and old log entries. Not a Quartz job, because those only run with a login
// provider.
public sealed class ProtocolShareCleanupService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IOptions<ProtocolSharingOptions> _options;
    private readonly ILogger<ProtocolShareCleanupService> _logger;

    public ProtocolShareCleanupService(IServiceScopeFactory scopes, IOptions<ProtocolSharingOptions> options,
        ILogger<ProtocolShareCleanupService> logger)
    {
        _scopes = scopes;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(30, _options.Value.CleanupIntervalSeconds));
        using var timer = new PeriodicTimer(interval);

        do
        {
            // Also runs if sharing was turned off, so that old files are deleted.
            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ProtocolShareService>().CleanupAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "share.cleanup failed");
            }
        } while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try
        {
            return await timer.WaitForNextTickAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
