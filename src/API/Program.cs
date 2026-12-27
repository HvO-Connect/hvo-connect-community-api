using System.Globalization;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography.X509Certificates;
using System.Threading.RateLimiting;
using API;
using API.Authorization;
using API.Controllers.CsvExport.Evaluator;
using API.Controllers.CsvExport.Normalizer;
using API.Controllers.CsvExport.Resolver;
using CsvFieldResolver = API.Controllers.CsvExport.Resolver.FieldResolver;
using API.Controllers.CsvExport.Service;
using API.Controllers.CsvExport.Writer;
using API.Data;
using API.Helpers;
using API.Jobs;
using API.Services.Encryption;
using API.Services;
using API.Services.Sharing;
using FS.Keycloak.RestApiClient.Authentication.Client;
using FS.Keycloak.RestApiClient.Authentication.ClientFactory;
using FS.Keycloak.RestApiClient.Authentication.Flow;
using HVO.Domain;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.CookiePolicy;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Minio;
using Npgsql;
using OpenSearch.Client;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Quartz;
using Scalar.AspNetCore;
using libsignal.util;

[assembly: InternalsVisibleTo("API.IntegrationTests")]
[assembly: InternalsVisibleTo("API.Tests")]

var builder = WebApplication.CreateBuilder(args);

// Time zone of the customer, for example "Europe/London". The default is Europe/Berlin. Used for PDFs, file names and
// jobs.
LocalDateTimeParser.ConfigureTimeZone(builder.Configuration["TIME_ZONE"]);

SensitiveLogging.Configure(builder.Configuration["LOG_SENSITIVE_DATA"]);

var authProvider = Environment.GetEnvironmentVariable("AUTH_PROVIDER_ID");
if (string.IsNullOrWhiteSpace(authProvider))
{
    throw new InvalidOperationException("AUTH_PROVIDER_ID environment variable must be set to 'keycloak' or 'hiorg'.");
}

authProvider = authProvider.Trim().ToLowerInvariant();
builder.Configuration["AuthProviderId"] = authProvider;

if (authProvider == "keycloak")
{
    var authority = builder.Configuration["AuthProviders:Keycloak:Authority"];
    var clientId = builder.Configuration["AuthProviders:Keycloak:ClientId"];
    var serviceClientId = builder.Configuration["AuthProviders:Keycloak:ServiceClientId"];
    var clientSecret = builder.Configuration["AuthProviders:Keycloak:ClientSecret"];
    var keycloakEndpoint = builder.Configuration["AuthProviders:Keycloak:KeycloakEndpoint"];

    if (!string.IsNullOrWhiteSpace(authority))
    {
        builder.Configuration["Authority"] = authority;
        builder.Configuration["Auth:TokenUrl"] = authority + "protocol/openid-connect/token";
        builder.Configuration["Auth:LogoutUrl"] = authority + "protocol/openid-connect/logout";
        builder.Configuration["Auth:CertsUrl"] = authority + "protocol/openid-connect/certs";
    }

    if (!string.IsNullOrWhiteSpace(clientId))
        builder.Configuration["ClientId"] = clientId;
    if (!string.IsNullOrWhiteSpace(clientSecret))
        builder.Configuration["ClientSecret"] = clientSecret;
    if (!string.IsNullOrWhiteSpace(serviceClientId))
        builder.Configuration["ServiceClientId"] = serviceClientId;
    if (!string.IsNullOrWhiteSpace(keycloakEndpoint))
        builder.Configuration["KeycloakEndpoint"] = keycloakEndpoint;
}
else if (authProvider == "hiorg")
{
    var authority = builder.Configuration["AuthProviders:HiOrg:Authority"];
    var clientId = builder.Configuration["AuthProviders:HiOrg:ClientId"];
    var authorizeUrl = builder.Configuration["AuthProviders:HiOrg:AuthorizeUrl"];
    var tokenUrl = builder.Configuration["AuthProviders:HiOrg:TokenUrl"];
    var refreshUrl = builder.Configuration["AuthProviders:HiOrg:RefreshUrl"];
    var logoutUrl = builder.Configuration["AuthProviders:HiOrg:LogoutUrl"];
    var certsUrl = builder.Configuration["AuthProviders:HiOrg:CertsUrl"];

    if (!string.IsNullOrWhiteSpace(authority))
        builder.Configuration["Authority"] = authority.TrimEnd('/');
    if (!string.IsNullOrWhiteSpace(clientId))
        builder.Configuration["ClientId"] = clientId;
    if (!string.IsNullOrWhiteSpace(authorizeUrl))
        builder.Configuration["Auth:AuthorizeUrl"] = authorizeUrl;
    if (!string.IsNullOrWhiteSpace(tokenUrl))
        builder.Configuration["Auth:TokenUrl"] = tokenUrl;
    if (!string.IsNullOrWhiteSpace(refreshUrl))
        builder.Configuration["Auth:RefreshUrl"] = refreshUrl;
    if (!string.IsNullOrWhiteSpace(logoutUrl))
        builder.Configuration["Auth:LogoutUrl"] = logoutUrl;
    if (!string.IsNullOrWhiteSpace(certsUrl))
        builder.Configuration["Auth:CertsUrl"] = certsUrl;
}
else
{
    throw new InvalidOperationException("AUTH_PROVIDER_ID must be either 'keycloak' or 'hiorg'.");
}

var jwtAudience = authProvider == "keycloak"
    ? "account"
    : builder.Configuration["ClientId"];
if (string.IsNullOrWhiteSpace(jwtAudience))
{
    throw new InvalidOperationException("JWT audience could not be determined for the selected auth provider.");
}

builder.Configuration["Auth:Audience"] = jwtAudience;

builder.Services.AddLogging();
var loggerFactory = LoggerFactory.Create(loggingBuilder =>
{
    loggingBuilder.AddConsole();
    loggingBuilder.AddOpenTelemetry();
});
builder.Services.AddDataProtection().SetApplicationName("HVO-API").SetDefaultKeyLifetime(TimeSpan.FromDays(30));
builder.Services.Configure<CookiePolicyOptions>(options =>
{
    options.MinimumSameSitePolicy = SameSiteMode.None;
    options.Secure = CookieSecurePolicy.Always;
    options.HttpOnly = HttpOnlyPolicy.Always;
    options.OnAppendCookie = context => context.CookieOptions.Domain = builder.Configuration["CookieBaseDomain"];
    options.OnDeleteCookie = context => context.CookieOptions.Domain = builder.Configuration["CookieBaseDomain"];
});
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.RequireHeaderSymmetry = false;
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor |
                               ForwardedHeaders.XForwardedProto;
    foreach (var ipAddress in (builder.Configuration.GetSection("KnownProxies").Get<List<string>>() ??
                               ["127.0.0.1"])
             .Select(IPAddress.Parse))
    {
        options.KnownProxies.Add(ipAddress);
    }
});

builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add(new Microsoft.AspNetCore.Mvc.TypeFilterAttribute(typeof(API.Filters.ModelStateLoggingFilter)));
});
builder.Services.AddResponseCaching();
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(config =>
    {
        config.WithOrigins(builder.Configuration.GetSection("AllowedOrigins").Get<List<string>>()?.ToArray() ??
                           ["localhost"]).AllowCredentials().AllowAnyHeader()
            .AllowAnyMethod().WithExposedHeaders("x-e2ee-reset").SetIsOriginAllowedToAllowWildcardSubdomains();
    });
});
builder.Services.AddQuartz(q =>
{
    q.UseInMemoryStore();
    JobKey? scheduleJob = null;
    JobKey? startupJob = null;

    var authOnboardingProvider = builder.Configuration["Auth:Onboarding:Provider"]?.ToLower();
    if (string.Equals(authOnboardingProvider, "keycloak",
            StringComparison.Ordinal))
    {
        scheduleJob = new JobKey(nameof(KeyCloakDataMigrationJob) + "-Schedule");
        startupJob = new JobKey(nameof(KeyCloakDataMigrationJob) + "-Startup");
    }
    else if (string.Equals(authOnboardingProvider, "hiorg", StringComparison.Ordinal))
    {
        scheduleJob = new JobKey(nameof(HiOrgDataMigrationJob) + "-Schedule");
        startupJob = new JobKey(nameof(HiOrgDataMigrationJob) + "-Startup");
    }
    else if (string.Equals(authOnboardingProvider, "ldap", StringComparison.Ordinal))
    {
        throw new NotSupportedException("LDAP is not supported.");
    }
    else if (string.Equals(authOnboardingProvider, "scim", StringComparison.Ordinal))
    {
        throw new NotSupportedException("SCIM is not yet supported.");
    }

    if (startupJob is null || scheduleJob is null)
        return;

    if (string.Equals(authOnboardingProvider, "keycloak", StringComparison.Ordinal))
    {
        q.AddJob<KeyCloakDataMigrationJob>(opts => opts
            .WithIdentity(scheduleJob)
            .WithDescription("KeyCloak user data migration - periodic")
            .StoreDurably(true));
        q.AddTrigger(opts =>
        {
            // Starts later, because without a start time it would run together with the startup job and create the
            // same users twice.
            opts.ForJob(scheduleJob)
                .WithIdentity("Schedule")
                .StartAt(DateTimeOffset.UtcNow.AddMinutes(50))
                .WithSimpleSchedule(s => s
                    .WithInterval(TimeSpan.FromMinutes(50))
                    .RepeatForever());
        });
        q.AddJob<KeyCloakDataMigrationJob>(opts => opts
            .WithIdentity(startupJob)
            .WithDescription("KeyCloak user data migration - on startup")
            .StoreDurably(true));

        q.AddTrigger(opts =>
        {
            opts.ForJob(startupJob)
                .WithIdentity("Startup")
                .StartNow();
        });
    }
    else if (string.Equals(authOnboardingProvider, "hiorg", StringComparison.Ordinal))
    {
        q.AddJob<HiOrgDataMigrationJob>(opts => opts
            .WithIdentity(scheduleJob)
            .WithDescription("HiOrg user data migration - periodic")
            .StoreDurably(true));
        q.AddTrigger(opts =>
        {
            // Starts later for the same reason as above.
            opts.ForJob(scheduleJob)
                .WithIdentity("Schedule")
                .StartAt(DateTimeOffset.UtcNow.AddMinutes(50))
                .WithSimpleSchedule(s => s
                    .WithInterval(TimeSpan.FromMinutes(50))
                    .RepeatForever());
        });
        q.AddJob<HiOrgDataMigrationJob>(opts => opts
            .WithIdentity(startupJob)
            .WithDescription("HiOrg user data migration - on startup")
            .StoreDurably(true));

        q.AddTrigger(opts =>
        {
            opts.ForJob(startupJob)
                .WithIdentity("Startup")
                .StartNow();
        });
    }

    // Removes unused devices, daily at 03:00 in the time zone of the customer.
    var deviceCleanupScheduleJob = new JobKey(nameof(DeviceCleanupJob) + "-Schedule");
    q.AddJob<DeviceCleanupJob>(opts => opts.WithIdentity(deviceCleanupScheduleJob));
    q.AddTrigger(opts =>
    {
        opts.ForJob(deviceCleanupScheduleJob)
            .WithIdentity("DeviceCleanup-Schedule")
            .WithCronSchedule("0 0 3 * * ?", x => x.InTimeZone(LocalDateTimeParser.TimeZone));
    });
    // Removes old error reports, daily at 03:30 in the time zone of the customer.
    var errorReportCleanupScheduleJob = new JobKey(nameof(ErrorReportCleanupJob) + "-Schedule");
    q.AddJob<ErrorReportCleanupJob>(opts => opts.WithIdentity(errorReportCleanupScheduleJob));
    q.AddTrigger(opts =>
    {
        opts.ForJob(errorReportCleanupScheduleJob)
            .WithIdentity("ErrorReportCleanup-Schedule")
            .WithCronSchedule("0 30 3 * * ?", x => x.InTimeZone(LocalDateTimeParser.TimeZone));
    });

    // Reminds users of drafts, daily at 06:00 in the time zone of the customer.
    q.AddJob<API.Jobs.DraftProtocolNotificationJob>(opts => opts.WithIdentity("DraftProtocolNotificationJob"));
    q.AddTrigger(opts =>
    {
        opts.ForJob("DraftProtocolNotificationJob")
            .WithIdentity("DraftProtocolNotificationJob-Trigger")
            .WithCronSchedule("0 0 6 * * ?", x => x.InTimeZone(LocalDateTimeParser.TimeZone));
    });
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddApiVersioning();
builder.Logging.AddOpenTelemetry(x =>
{
    x.IncludeScopes = true;
    x.IncludeFormattedMessage = true;
});
// Logging does not use the resource of metrics and tracing, so it needs its own.
var otelServiceName = builder.Configuration["OTEL_SERVICE_NAME"] ?? "HVO-API";
void ConfigureHvoResource(ResourceBuilder resourceBuilder) => resourceBuilder.AddService(otelServiceName);
builder.Services.ConfigureOpenTelemetryLoggerProvider(logging => logging.ConfigureResource(ConfigureHvoResource));
builder.Services.AddOpenTelemetry().ConfigureResource(ConfigureHvoResource).WithMetrics(x =>
{
    x.AddRuntimeInstrumentation().AddHttpClientInstrumentation().AddAspNetCoreInstrumentation().AddMeter(
        "Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Hosting.HttpRequestIn",
        "Microsoft.AspNetCore.Hosting.HttpRequestOut", "Microsoft.AspNetCore.Hosting.Server.Kestrel",
        "System.Net.Http", "API");
}).WithTracing(x =>
{
    if (builder.Environment.IsDevelopment())
    {
        x.SetSampler<AlwaysOnSampler>();
    }

    x.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddSource(Quartz.Diagnostics.QuartzInstrumentation.ActivitySourceName).AddNpgsql()
        .AddEntityFrameworkCoreInstrumentation();
});
builder.Services.AddHealthChecks().AddCheck("self", () => HealthCheckResult.Healthy());

builder.Services.ConfigureHttpClientDefaults(http => http.AddStandardResilienceHandler());

builder.Services.AddMetrics();

builder.Services.Configure<OpenTelemetryLoggerOptions>(logging => logging.AddOtlpExporter());
builder.Services.ConfigureOpenTelemetryMeterProvider(meter => meter.AddOtlpExporter());
builder.Services.ConfigureOpenTelemetryTracerProvider(tracer => tracer.AddOtlpExporter());
try
{
    builder.Services.AddMinio(opts =>
    {
        var minioConnectionString = builder.Configuration["MinioConnectionString"];
        var endpoint = builder.Configuration["MinioUrl"];
        var accessKey = builder.Configuration["MinioAccessKey"];
        var secretKey = builder.Configuration["MinioSecretKey"];
        var useSslRaw = builder.Configuration["MinioUseSSL"];
        var region = builder.Configuration["MinioRegion"];
        if (minioConnectionString is not null)
        {
            static Dictionary<string, string> ParseConnectionStringToDict(string conString)
            {
                var pairs = conString.Split(';');
                return pairs.ToDictionary(x => x.Split('=')[0], x => x.Split('=')[1], StringComparer.Ordinal);
            }

            var config = ParseConnectionStringToDict(minioConnectionString);
            endpoint = config["Endpoint"];
            accessKey = config["AccessKey"];
            secretKey = config["SecretKey"];
            useSslRaw = config.GetValueOrDefault("UseSSL", useSslRaw ?? string.Empty);
            region = config.GetValueOrDefault("Region", region ?? string.Empty);
        }

        if (endpoint is null || accessKey is null || secretKey is null)
        {
            return;
        }

        // The local MinIO has no TLS. Hosted storage needs MinioUseSSL=true and sometimes MinioRegion.
        var useSsl = bool.TryParse(useSslRaw, out var parsedSsl) && parsedSsl;

        opts.WithEndpoint(endpoint)
            .WithCredentials(accessKey, secretKey)
            .WithSSL(useSsl);

        if (!string.IsNullOrWhiteSpace(region))
        {
            opts.WithRegion(region);
        }
    });
}
catch (Exception e)
{
    var logger = loggerFactory.CreateLogger("Startup");
    logger.LogError(e, "Failed to connect to minio");
}

builder.Services.AddSingleton<IOpenSearchClient>(provider => {
    var openSearchUrl = builder.Configuration["OpenSearchUrl"];
    if (string.IsNullOrEmpty(openSearchUrl))
    {
        var logger = provider.GetRequiredService<ILogger<Program>>();
        logger.LogWarning("OpenSearchUrl configuration is missing. OpenSearch functionality will be unavailable.");
        return null;
    }

    var connectionSettings = new ConnectionSettings(new Uri(openSearchUrl));

    // Only needed if the security plugin of OpenSearch is active.
    var openSearchUsername = builder.Configuration["OpenSearchUsername"];
    var openSearchPassword = builder.Configuration["OpenSearchPassword"];
    if (!string.IsNullOrEmpty(openSearchUsername) && !string.IsNullOrEmpty(openSearchPassword))
    {
        connectionSettings = connectionSettings.BasicAuthentication(openSearchUsername, openSearchPassword);
    }

    // OpenSearch can use a certificate of our own CA, which is checked here.
    var openSearchCaCertPath = builder.Configuration["OpenSearchCaCertPath"];
    if (!string.IsNullOrEmpty(openSearchCaCertPath) && File.Exists(openSearchCaCertPath))
    {
        var caCertificate = X509CertificateLoader.LoadCertificateFromFile(openSearchCaCertPath);
        var logger = provider.GetRequiredService<ILogger<Program>>();
        connectionSettings = connectionSettings.ServerCertificateValidationCallback((_, certificate, chain, errors) =>
            OpenSearchCertificateCheck.IsTrusted(certificate, chain, errors, caCertificate, logger));
    }

    return new OpenSearchClient(connectionSettings);
});

if (authProvider == "keycloak")
{
    builder.Services.AddTransient<AuthenticationHttpClient>(x =>
    {
        var authority = builder.Configuration["Authority"];
        var realm = authority?[(authority.IndexOf("/realms/", StringComparison.Ordinal) + 8)..^1];
        var credentials = new FS.Keycloak.RestApiClient.Authentication.Flow.ClientCredentialsFlow
        {
            KeycloakUrl = authority?[..authority.IndexOf("/realms", StringComparison.Ordinal)],
            Realm = realm,
            ClientId = builder.Configuration["ServiceClientId"],
            ClientSecret = builder.Configuration["ClientSecret"],
        };
        return AuthenticationHttpClientFactory.Create(credentials);
    });
}
builder.Services.AddDbContextPool<ApplicationDbContext>(o =>
{
    if (builder.Configuration.GetValue<string>("DBConnectionString") is not null)
    {
        o.UseNpgsql(builder.Configuration.GetValue<string>("DBConnectionString"));
    }
    else
    {
        o.UseNpgsql(
            $"Host={builder.Configuration["DBHost"]};Username={builder.Configuration["DBUsername"]};Password={builder.Configuration["DBPassword"]};Database={builder.Configuration["DBDatabase"]};Port={builder.Configuration["DBPort"]}");
    }

    // EF warns about the query filter of UserEntity. This is harmless, because the affected entities never include
    // the user.

    o.UseSeeding((context, _) =>
    {
        var role = context.Set<ApplicationRole>().FirstOrDefault(x => x.Name == "Default_ApplicationRole");
        if (role is null)
        {
            context.Set<ApplicationRole>().Add(new ApplicationRole()
            {
                Name = "Default_ApplicationRole",
                Permissions =
                [
                    new(identifier: "create_role"),
                    new(identifier: "create_group"),
                    new(identifier: "manage_group")
                ],
            });
            context.SaveChanges();
        }

        if (!context.Set<API.Data.Encryption.ServerConfig>().Any())
        {
            var rng = new Random();
            context.Set<API.Data.Encryption.ServerConfig>().Add(new API.Data.Encryption.ServerConfig
            {
                Id = Guid.NewGuid(),
                // Signal only allows 1 to 16383.
                ServerDeviceId = rng.Next(1, 16384),
                CreatedAt = DateTimeOffset.UtcNow
            });
            context.SaveChanges();
        }
    });
    o.UseAsyncSeeding(async (context, _, ct) =>
    {
        var role = await context.Set<ApplicationRole>().FirstOrDefaultAsync(x => x.Name == "Default_ApplicationRole", ct);
        if (role is null)
        {
            await context.Set<ApplicationRole>().AddAsync(new ApplicationRole()
            {
                Name = "Default_ApplicationRole",
                Permissions =
                [
                    new(identifier: "create_role"),
                    new(identifier: "create_group"),
                    new(identifier: "manage_group")
                ],
            }, ct);
            await context.SaveChangesAsync(ct);
        }

        if (!await context.Set<API.Data.Encryption.ServerConfig>().AnyAsync(ct))
        {
            var rng = new Random();
            await context.Set<API.Data.Encryption.ServerConfig>().AddAsync(new API.Data.Encryption.ServerConfig
            {
                Id = Guid.NewGuid(),
                // Signal only allows 1 to 16383.
                ServerDeviceId = rng.Next(1, 16384),
                CreatedAt = DateTimeOffset.UtcNow
            }, ct);
            await context.SaveChangesAsync(ct);
        }
    });
    if (SensitiveLogging.Enabled)
    {
        o.EnableSensitiveDataLogging();
    }

    o.UseLoggerFactory(loggerFactory);
});

builder.Services.AddDataProtection().SetApplicationName("HVO-API").SetDefaultKeyLifetime(TimeSpan.FromDays(30))
    .PersistKeysToDbContext<ApplicationDbContext>();

builder.Services.AddRateLimiter(options =>
{
    options.OnRejected = (context, _) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter =
                ((int)retryAfter.TotalSeconds).ToString(NumberFormatInfo.InvariantInfo);
        }

        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.HttpContext.RequestServices.GetService<ILoggerFactory>()?
            .CreateLogger("Microsoft.AspNetCore.RateLimitingMiddleware")
            .LogWarning("OnRejected: {GetUserEndPoint}", context.HttpContext.Request.Path);

        return new ValueTask();
    };
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Stricter limit per IP, because this endpoint needs no login.
    options.AddPolicy(API.Controllers.ErrorReportController.LoginRateLimitPolicy, context =>
    {
        var section = builder.Configuration.GetSection("ErrorReports:LoginRateLimit");
        return RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "default",
            _ => new FixedWindowRateLimiterOptions
            {
                AutoReplenishment = true,
                PermitLimit = section.GetValue<int?>("PermitLimit") ?? 5,
                QueueLimit = 0,
                Window = TimeSpan.FromMinutes(section.GetValue<int?>("WindowMinutes") ?? 60)
            });
    });
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        var partitionKey = context.Connection.RemoteIpAddress?.ToString() ?? "default";

        // Does not work inside of Docker.
        if (context.Connection.RemoteIpAddress != null && IPAddress.IsLoopback(context.Connection.RemoteIpAddress) &&
            builder.Configuration
                .GetSection("RateLimiting")
                .GetValue<bool>("DisableLocalBypass"))
        {
            return RateLimitPartition.GetNoLimiter(partitionKey);
        }

        var secondsPerInterval =
            builder.Configuration.GetSection("RateLimiting").GetValue<int?>("SecondsPerWindow") ?? 60;
        var requestsPerSecondLimit =
            builder.Configuration.GetSection("RateLimiting").GetValue<int?>("RequestsPerSecond") ?? 100;
        var permitLimit = builder.Configuration.GetSection("RateLimiting").GetValue<int?>("PermitLimit") ??
                          requestsPerSecondLimit * secondsPerInterval;
        var queueLimit = builder.Configuration.GetSection("RateLimiting").GetValue<int?>("QueueLimit") ?? 0;
        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            AutoReplenishment = true,
            PermitLimit = permitLimit,
            QueueLimit = queueLimit,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            Window = TimeSpan.FromSeconds(secondsPerInterval)
        });
    });
});

// Must be a singleton, so that all requests share the same locks.
builder.Services.AddSingleton<API.Services.Encryption.SessionLockManager>();
builder.Services.AddOpenApi(options =>
{
    options.AddOperationTransformer<API.Docs.E2eeBinaryOperationTransformer>();
});
builder.Services.AddQuartzHostedService(opts => opts.WaitForJobsToComplete = true);
builder.Services.AddAuthentication(options =>
{
    options.DefaultScheme = "SmartAuth";
    options.DefaultChallengeScheme = "SmartAuth";
})
.AddPolicyScheme("SmartAuth", "Selects auth based on Authorization header", options =>
{
    options.ForwardDefaultSelector = context =>
    {
        var authHeader = context.Request.Headers.Authorization.ToString();
        return !string.IsNullOrWhiteSpace(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? JwtBearerDefaults.AuthenticationScheme
            : CookieAuthenticationDefaults.AuthenticationScheme;
    };
})
.AddCookie().AddOpenIdConnect(o =>
{
    o.ClientId = builder.Configuration["ClientId"];
    o.ClientSecret = builder.Configuration["ClientSecret"];
    o.Authority = builder.Configuration["Authority"];
    o.ResponseType = OpenIdConnectResponseType.Code;
    o.GetClaimsFromUserInfoEndpoint = true;
    o.CallbackPath = "/v1/auth/signin-oidc";
    o.SignedOutCallbackPath = "/v1/auth/signout-oidc";
    o.RequireHttpsMetadata = !builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing");
    o.SkipUnrecognizedRequests = true;
}).AddJwtBearer(options =>
{
    options.IncludeErrorDetails = true;
    options.Authority = builder.Configuration["Authority"];
    var audience = builder.Configuration["Auth:Audience"];
    if (!string.IsNullOrWhiteSpace(audience))
    {
        options.Audience = audience;
    }
    options.RequireHttpsMetadata =
        !builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing");
    options.TokenValidationParameters.RequireAudience = true;
    options.TokenValidationParameters.RequireExpirationTime = true;
    options.TokenValidationParameters.ValidateAudience = true;
    options.TokenValidationParameters.ValidateLifetime = true;
    options.TokenValidationParameters.ValidateIssuer = authProvider == "keycloak";
    options.TokenValidationParameters.ValidateIssuerSigningKey = true;
    options.TokenValidationParameters.RequireSignedTokens = true;
});
builder.Services.AddAuthorizationBuilder()
    .SetDefaultPolicy(new AuthorizationPolicyBuilder()
        .AddAuthenticationSchemes(CookieAuthenticationDefaults.AuthenticationScheme,
            OpenIdConnectDefaults.AuthenticationScheme, JwtBearerDefaults.AuthenticationScheme)
        .RequireAuthenticatedUser().Build());

builder.Services.Configure<EmailSettings>(builder.Configuration.GetSection("Email"));
builder.Services.AddTransient<IEmailSender, SmtpEmailSender>();
builder.Services.AddTransient<NotificationService>();

builder.Services.AddScoped<API.Services.Export.IExportStorageService,
    API.Services.Export.MinioExportStorageService>();
builder.Services.AddScoped<API.Services.Export.IExportFilterService,
    API.Services.Export.ExportFilterService>();

builder.Services.AddTransient<HiOrgDataMigrationJob>();

builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionRequirementPolicyProvider>();
builder.Services.AddSingleton<IAuthorizationHandler, PermissionRequirementHandler>();

builder.Services.Configure<SignalProtocolOptions>(builder.Configuration.GetSection("Encryption:SignalProtocol"));
builder.Services.AddProtocolSharing(builder.Configuration);
builder.Services.AddScoped<IDeviceService, DeviceService>();
builder.Services.AddScoped<ISessionService, SessionService>();
builder.Services.AddSingleton<API.Services.Encryption.DoubleRatchet.IDoubleRatchetService,
    API.Services.Encryption.DoubleRatchet.DoubleRatchetService>();
builder.Services.AddScoped<IEncryptionService, EncryptionService>();

// Key for the local database of the web app
builder.Services.AddOptions<API.Services.WebStorage.WebStorageKeyOptions>()
    .Bind(builder.Configuration.GetSection(API.Services.WebStorage.WebStorageKeyOptions.SectionName))
    .Validate(o => string.IsNullOrWhiteSpace(o.MasterKey) || o.TryGetMasterKey(out _),
        "WebStorageKey:MasterKey must be 32 bytes, Base64-encoded.")
    .ValidateOnStart();
builder.Services.AddScoped<API.Services.WebStorage.IWebStorageKeyService, API.Services.WebStorage.WebStorageKeyService>();


builder.Services.AddMediatR(cfg =>
{
    cfg.MaxTypesClosing = 0;
    cfg.RegisterGenericHandlers = true;
    cfg.RegisterServicesFromAssembly(Assembly.GetExecutingAssembly());
});

// Errors are handled and logged by our own filter.
builder.Services.Configure<Microsoft.AspNetCore.Mvc.ApiBehaviorOptions>(opts =>
{
    opts.SuppressModelStateInvalidFilter = true;
});

builder.Services.AddScoped<ProtocolResolver>();
builder.Services.AddScoped<TemplateVersionResolver>();
builder.Services.AddScoped<CsvFieldResolver>();
builder.Services.AddScoped<FieldValueResolver>();
builder.Services.AddScoped<VehicleTripResolver>();

builder.Services.AddScoped<SimpleFieldValueNormalizer>();
builder.Services.AddScoped<MeasurementFieldValueNormalizer>();
builder.Services.AddScoped<PersonFieldValueNormalizer>();
builder.Services.AddScoped<InjuryMapFieldValueNormalizer>();
builder.Services.AddScoped<VolumeInFieldValueNormalizer>();
builder.Services.AddScoped<VolumeOutFieldValueNormalizer>();
builder.Services.AddScoped<MultipleAidServicesFieldValueNormalizer>();

builder.Services.AddScoped<BasicStatisticEvaluator>();
builder.Services.AddScoped<FieldAnalysisStatisticEvaluator>();
builder.Services.AddScoped<FieldSumStatisticEvaluator>();
builder.Services.AddScoped<DurationStatisticEvaluator>();
builder.Services.AddScoped<HelperHoursStatisticEvaluator>();
builder.Services.AddScoped<VehicleTripStatisticEvaluator>();

builder.Services.AddScoped<BasicStatisticWriter>();
builder.Services.AddScoped<FieldAnalysisStatisticWriter>();
builder.Services.AddScoped<FieldSumStatisticWriter>();
builder.Services.AddScoped<DurationStatisticWriter>();
builder.Services.AddScoped<HelperHoursStatisticWriter>();
builder.Services.AddScoped<VehicleTripStatisticWriter>();
builder.Services.AddScoped<VehicleTripStatisticPdfWriter>();
builder.Services.AddScoped<CsvArchiveWriter>();
builder.Services.AddScoped<AllGroupsCsvWriter>();

builder.Services.AddScoped<CsvExportService>();

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    db.Database.SetCommandTimeout(TimeSpan.FromSeconds(120)); // More time for the migrations
    await db.Database.MigrateAsync(cancellationToken: app.Lifetime.ApplicationStopping).ConfigureAwait(true);

    var role = await db.Set<ApplicationRole>().FirstOrDefaultAsync(x => x.Name == "Default_ApplicationRole", app.Lifetime.ApplicationStopping);
    if (role is null)
    {
        db.Set<ApplicationRole>().Add(new ApplicationRole
        {
            Name = "Default_ApplicationRole",
            Permissions =
            [
                new(identifier: "create_role"),
                new(identifier: "create_group"),
                new(identifier: "manage_group")
            ],
        });
        await db.SaveChangesAsync(app.Lifetime.ApplicationStopping);
    }

    // Creates the id of the server once.
    if (!await db.Set<API.Data.Encryption.ServerConfig>().AnyAsync(app.Lifetime.ApplicationStopping))
    {
        var rng = new Random();
        db.Set<API.Data.Encryption.ServerConfig>().Add(new API.Data.Encryption.ServerConfig
        {
            Id = Guid.NewGuid(),
            // Signal only allows 1 to 16383.
            ServerDeviceId = rng.Next(1, 16384),
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(app.Lifetime.ApplicationStopping);
    }

    var serverConfig = await db.Set<API.Data.Encryption.ServerConfig>().FirstAsync(app.Lifetime.ApplicationStopping);
    var serverDeviceId = serverConfig.ServerDeviceId;
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

    try
    {
        var systemUser = await db.UserEntities.FirstOrDefaultAsync(u => u.AuthProvider == "system" && u.AuthProviderUserId == "system-e2ee-server", app.Lifetime.ApplicationStopping);

        if (systemUser == null)
        {
            logger.LogInformation("Creating System User for E2EE");
            systemUser = new UserEntity
            {
                Id = Guid.NewGuid(),
                FirstName = "System",
                LastName = "E2EE-Server",
                Name = "System E2EE-Server",
                Email = "system.e2ee@hvo-connect.local",
                AuthProvider = "system",
                AuthProviderUserId = "system-e2ee-server",
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            db.UserEntities.Add(systemUser);
            await db.SaveChangesAsync(app.Lifetime.ApplicationStopping);
            logger.LogInformation("System User created for E2EE with ID: {UserId}", systemUser.Id);
        }
        else
        {
            logger.LogInformation("Using existing System User for E2EE: {UserId}", systemUser.Id);
        }

        var existingServerDevice = await db.Devices
            .FirstOrDefaultAsync(d => d.DeviceId == serverDeviceId, app.Lifetime.ApplicationStopping);

        // Creates new keys if the variable is set.
        var forceRegenerate = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("REGENERATE_SERVER_DEVICE"));
        logger.LogDebug("Regenerate server device: {ForceRegenerate}", forceRegenerate);

        if (existingServerDevice == null || forceRegenerate)
        {
            logger.LogInformation("Initializing Server Device for E2EE: DeviceId={ServerDeviceId}", serverDeviceId);

            var deviceService = scope.ServiceProvider.GetRequiredService<IDeviceService>();

            var identityKeyPair = KeyHelper.generateIdentityKeyPair();
            const uint signedPreKeyId = 1;
            var signedPreKeyRecord = KeyHelper.generateSignedPreKey(identityKeyPair, signedPreKeyId);
            var preKeys = deviceService.GenerateOneTimePreKeys(50);
            var signedPreKeyPublic = signedPreKeyRecord.getKeyPair().getPublicKey().serialize();
            var signedPreKeyPrivate = signedPreKeyRecord.getKeyPair().getPrivateKey().serialize();
            var registrationId = checked((int)KeyHelper.generateRegistrationId(false));

            var serverDevice = new API.Data.Encryption.DeviceEntity
            {
                Id = Guid.NewGuid(),
                UserId = systemUser.Id,
                DeviceId = serverDeviceId,
                DeviceName = "HVO-Server-Device",
                RegistrationId = registrationId,
                IdentityPublicKey = Convert.ToBase64String(identityKeyPair.getPublicKey().serialize()),
                SignedPreKeyId = checked((int)signedPreKeyId),
                SignedPreKeyPublic = Convert.ToBase64String(signedPreKeyPublic),
                SignedPreKeySignature = Convert.ToBase64String(signedPreKeyRecord.getSignature()),
                SignedPreKeyPrivate = Convert.ToBase64String(signedPreKeyPrivate),
                IdentityPrivateKey = Convert.ToBase64String(identityKeyPair.getPrivateKey().serialize()),
                SignedPreKeyCreatedAt = DateTimeOffset.UtcNow,
                IsActive = true,
                LastActivityAt = DateTimeOffset.UtcNow,
                CreatedAt = DateTimeOffset.UtcNow,
            };

            db.Devices.Add(serverDevice);
            await db.SaveChangesAsync(app.Lifetime.ApplicationStopping);

            if (preKeys.Count > 0)
            {
                var preKeyEntities = preKeys.Select((pk, idx) => new API.Data.Encryption.PreKeyEntity
                {
                    Id = Guid.NewGuid(),
                    DeviceEntityId = serverDevice.Id,
                    PreKeyId = pk.KeyId,
                    PublicKey = pk.PublicKey,
                    PrivateKey = pk.PrivateKey,
                    IsUsed = false,
                    UploadedAt = DateTimeOffset.UtcNow
                }).ToList();

                db.PreKeys.AddRange(preKeyEntities);
                await db.SaveChangesAsync(app.Lifetime.ApplicationStopping);
                logger.LogInformation("Server Device initialized with {PreKeyCount} one-time pre-keys", preKeyEntities.Count);
            }

            logger.LogInformation("Server Device successfully registered for E2EE: Id={DeviceEntityId}, DeviceId={ServerDeviceId}",
                serverDevice.Id, serverDeviceId);
        }
        else
        {
            bool hasValidSignatureFormat = !string.IsNullOrEmpty(existingServerDevice.SignedPreKeySignature);
            // Without private keys or with old placeholder keys, the device can't be used.
            bool hasNullPrivateKeys = string.IsNullOrEmpty(existingServerDevice.IdentityPrivateKey)
                                   || string.IsNullOrEmpty(existingServerDevice.SignedPreKeyPrivate);
            bool likelyOldKeys = hasNullPrivateKeys
                                  || existingServerDevice.SignedPreKeySignature == "server-generated"
                                  || (existingServerDevice.SignedPreKeySignature?.Length ?? 0) < 50;

            if (likelyOldKeys || forceRegenerate)
            {
                var regenerateReason = forceRegenerate
                    ? "REGENERATE_SERVER_DEVICE flag is set"
                    : hasNullPrivateKeys
                        ? $"server device is missing private keys (IdentityPrivateKey={existingServerDevice.IdentityPrivateKey is null}, SignedPreKeyPrivate={existingServerDevice.SignedPreKeyPrivate is null})"
                        : "detected old server device with invalid/placeholder keys";
                logger.LogWarning("Regenerating server device for E2EE - Reason: {Reason}. Deleting old keys...", regenerateReason);

                var oldPreKeys = await db.PreKeys
                    .Where(pk => pk.DeviceEntityId == existingServerDevice.Id)
                    .ToListAsync(app.Lifetime.ApplicationStopping);
                db.PreKeys.RemoveRange(oldPreKeys);
                db.Devices.Remove(existingServerDevice);
                await db.SaveChangesAsync(app.Lifetime.ApplicationStopping);

                var deviceService = scope.ServiceProvider.GetRequiredService<IDeviceService>();
                var identityKeyPair = KeyHelper.generateIdentityKeyPair();
                const uint signedPreKeyId = 1;
                var signedPreKeyRecord = KeyHelper.generateSignedPreKey(identityKeyPair, signedPreKeyId);
                var preKeys = deviceService.GenerateOneTimePreKeys(50);
                var signedPreKeyPublic = signedPreKeyRecord.getKeyPair().getPublicKey().serialize();
                var signedPreKeyPrivate = signedPreKeyRecord.getKeyPair().getPrivateKey().serialize();
                var registrationId = checked((int)KeyHelper.generateRegistrationId(false));

                var newServerDevice = new API.Data.Encryption.DeviceEntity
                {
                    Id = Guid.NewGuid(),
                    UserId = systemUser.Id,
                    DeviceId = serverDeviceId,
                    DeviceName = "HVO-Server-Device",
                    RegistrationId = registrationId,
                    IdentityPublicKey = Convert.ToBase64String(identityKeyPair.getPublicKey().serialize()),
                    SignedPreKeyId = checked((int)signedPreKeyId),
                    SignedPreKeyPublic = Convert.ToBase64String(signedPreKeyPublic),
                    SignedPreKeySignature = Convert.ToBase64String(signedPreKeyRecord.getSignature()),
                    SignedPreKeyPrivate = Convert.ToBase64String(signedPreKeyPrivate),
                    IdentityPrivateKey = Convert.ToBase64String(identityKeyPair.getPrivateKey().serialize()),
                    SignedPreKeyCreatedAt = DateTimeOffset.UtcNow,
                    IsActive = true,
                    LastActivityAt = DateTimeOffset.UtcNow,
                    CreatedAt = DateTimeOffset.UtcNow,
                };

                db.Devices.Add(newServerDevice);
                await db.SaveChangesAsync(app.Lifetime.ApplicationStopping);

                if (preKeys.Count > 0)
                {
                    var preKeyEntities = preKeys.Select((pk, idx) => new API.Data.Encryption.PreKeyEntity
                    {
                        Id = Guid.NewGuid(),
                        DeviceEntityId = newServerDevice.Id,
                        PreKeyId = pk.KeyId,
                        PublicKey = pk.PublicKey,
                        PrivateKey = pk.PrivateKey,
                        IsUsed = false,
                        UploadedAt = DateTimeOffset.UtcNow
                    }).ToList();

                    db.PreKeys.AddRange(preKeyEntities);
                    await db.SaveChangesAsync(app.Lifetime.ApplicationStopping);
                    logger.LogInformation("Server Device REGENERATED with Signal-compatible keys and {PreKeyCount} pre-keys", preKeyEntities.Count);
                }
            }
            else
            {
                logger.LogInformation("Server Device already exists with Signal-compatible keys: Id={DeviceEntityId}, DeviceId={ServerDeviceId}",
                    existingServerDevice.Id, serverDeviceId);
            }
        }
    }
    catch (Exception ex)
    {
        logger.LogWarning(ex, "Could not initialize E2EE Server Device. E2EE will be unavailable until manually configured.");
        // The server also starts without encryption.
    }

    var os = scope.ServiceProvider.GetRequiredService<IOpenSearchClient>();
    string[] indices = ["templates", "protocols"];

    // OpenSearch may need some time to start.
    const int openSearchMaxAttempts = 10;
    for (var attempt = 1; attempt <= openSearchMaxAttempts; attempt++)
    {
        var ping = await os.PingAsync(ct: app.Lifetime.ApplicationStopping).ConfigureAwait(true);
        if (ping.IsValid)
        {
            break;
        }

        if (attempt == openSearchMaxAttempts)
        {
            throw new InvalidOperationException("OpenSearch is not reachable");
        }

        var delay = TimeSpan.FromSeconds(Math.Pow(2, attempt - 1));
        logger.LogWarning(
            "OpenSearch is not reachable on attempt {Attempt}/{MaxAttempts}. Retrying in {Delay}...",
            attempt,
            openSearchMaxAttempts,
            delay);
        await Task.Delay(delay, app.Lifetime.ApplicationStopping).ConfigureAwait(true);
    }


    await os.Indices.CreateAsync(indices[0], ct: app.Lifetime.ApplicationStopping).ConfigureAwait(true);
    // The mapping is too complex to be created automatically.
    var crateProtocolsIndex = await os.Indices.CreateAsync(indices[1], c => c
        .Map<ProtocolOwner>(m => m
            .Properties(p => p
                .Keyword(k => k.Name(n => n.Id))
                .Object<ProtocolModel>(o => o
                    .Name(n => n.ProtocolModel)
                    .Properties(pp => pp
                        .Keyword(k => k.Name(n => n.Id))
                        .Text(t => t.Name(n => n.NameFieldOfProtocol))
                        .Boolean(b => b.Name(n => n.markAsDraft))
                        .Date(d => d.Name(n => n.date))
                        .Number(n => n.Name(nn => nn.State).Type(NumberType.Byte))
                        .Nested<FilledSchema>(n => n
                            .Name(nn => nn.Schema)
                            .Properties(np => np
                                .Text(t => t.Name(nnn => nnn.Name))
                                .Text(t => t.Name(n => n.comment))
                                .Nested<FilledElements>(ne => ne
                                    .Name(nnn => nnn.Elements)
                                    .Properties(ep => ep
                                        .Keyword(k => k.Name(nnnn => nnnn.ID))
                                        .Text(t => t.Name(nnnn => nnnn.Value))
                                        .Boolean(b => b.Name(nnnn => nnnn.DeactivateMandatory))
                                        .Boolean(b => b.Name(nnnn => nnnn.MandatoryDeactivatedByRuleset))
                                        .Boolean(b => b.Name(nnnn => nnnn.HiddenByRuleset))
                                        .Nested<FilledElementHistory>(nh => nh
                                            .Name(nnnnn => nnnnn.History)
                                            .Properties(hp => hp
                                                .Text(t => t.Name(nnnnnn => nnnnnn.Value))
                                                .Boolean(b => b.Name(nnnnnn => nnnnnn.DeactivateMandatory))
                                                .Boolean(b => b.Name(nnnnnn => nnnnnn.MandatoryDeactivatedByRuleset))
                                                .Boolean(b => b.Name(nnnn => nnnn.HiddenByRuleset))
                                                .Date(d => d.Name(nnnnnn => nnnnnn.ModifiedAt))
                                                .Text(t => t.Name(nnnnnn => nnnnnn.ModifiedBy))
                                            )
                                        )
                                    )
                                )
                            )
                        )
                    )
                )
                .Keyword(k => k.Name(n => n.userID))
                .Keyword(k => k.Name(n => n.revUserID))
                .Keyword(k => k.Name(n => n.groupID))
            )
        ), ct: app.Lifetime.ApplicationStopping).ConfigureAwait(true);
}

if (SensitiveLogging.Enabled)
{
    app.Logger.LogWarning("LOG_SENSITIVE_DATA is on. The log can contain personal data, never use this in production.");
}

app.UseForwardedHeaders();
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
    app.UseDeveloperExceptionPage();
}
else
{
}

app.UseHttpsRedirection();
app.UseResponseCaching();

app.MapHealthChecks("/health");
app.MapHealthChecks("/alive", new HealthCheckOptions { Predicate = r => r.Tags.Contains("alive") });

app.UseRouting();
app.UseCors();
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

await app.RunAsync().ConfigureAwait(false);
