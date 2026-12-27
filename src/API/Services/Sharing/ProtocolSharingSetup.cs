using System.Threading.RateLimiting;

namespace API.Services.Sharing;

public static class ProtocolSharingSetup
{
    public const string ViewerCorsPolicy = "ShareViewer";
    public const string PublicRateLimitPolicy = "share-public";

    // If sharing is off, nothing is reachable, but old files are still deleted.
    public static IServiceCollection AddProtocolSharing(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ProtocolSharingOptions>(configuration.GetSection(ProtocolSharingOptions.SectionName));
        var options = configuration.GetSection(ProtocolSharingOptions.SectionName).Get<ProtocolSharingOptions>()
                      ?? new ProtocolSharingOptions();

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ShareAttemptGuard>();
        services.AddSingleton<IShareObjectStore, MinioShareObjectStore>();
        services.AddScoped<ProtocolShareService>();
        services.AddHostedService<ProtocolShareCleanupService>();

        // Only the viewer may call these endpoints, without a login and only with the needed methods and headers.
        services.AddCors(cors => cors.AddPolicy(ViewerCorsPolicy, policy =>
        {
            var origins = options.ViewerOrigins.Where(o => !string.IsNullOrWhiteSpace(o)).ToArray();
            if (origins.Length > 0)
                policy.WithOrigins(origins);
            policy.WithMethods("GET", "POST")
                .WithHeaders("Content-Type")
                .WithExposedHeaders("X-Share-Remaining", "X-Share-Expires", "Retry-After")
                .SetPreflightMaxAge(TimeSpan.FromMinutes(10));
        }));

        services.AddRateLimiter(limiter =>
        {
            // 429 instead of the default 503
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.AddPolicy(PublicRateLimitPolicy, context =>
            RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = Math.Max(1, options.PublicRequestsPerMinute),
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));
        });

        return services;
    }
}
