using System.Globalization;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.RateLimiting;
using API;
using API.Authorization;
using API.Controllers;
using API.Data;
using API.Jobs;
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
using Quartz.AspNetCore;
using Scalar.AspNetCore;

[assembly: InternalsVisibleTo("API.IntegrationTests")]

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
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

builder.Services.AddControllersWithViews();
builder.Services.AddResponseCaching();
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(config =>
    {
        config.WithOrigins(builder.Configuration.GetSection("AllowedOrigins").Get<List<string>>()?.ToArray() ??
                           ["localhost"]).AllowCredentials().AllowAnyHeader()
            .AllowAnyMethod().SetIsOriginAllowedToAllowWildcardSubdomains();
    });
});
builder.Services.AddQuartz(q =>
{
    q.UseInMemoryStore();
    JobKey? scheduleJob = null;
    JobKey? startupJob = null;

    var authOnboardingProvider = builder.Configuration["Auth:Onboarding:Provider"]?.ToLower();
    // Support multiple auth providers
    if (string.Equals(authOnboardingProvider, "keycloak",
            StringComparison.Ordinal))
    {
        scheduleJob = new JobKey(nameof(KeyCloakDataMigrationJob) + "-Schedule");
        startupJob = new JobKey(nameof(KeyCloakDataMigrationJob) + "-Startup");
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

    q.AddJob<KeyCloakDataMigrationJob>(opts => opts.WithIdentity(scheduleJob));
    q.AddTrigger(opts =>
    {
        opts.ForJob(scheduleJob)
            .WithIdentity("Schedule")
            .WithCronSchedule("0 0 */2 * * ?");
    });
    q.AddJob<KeyCloakDataMigrationJob>(opts => opts.WithIdentity(startupJob));

    q.AddTrigger(opts =>
    {
        opts.ForJob(startupJob)
            .WithIdentity("Startup")
            .StartNow();
    });
});

// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddApiVersioning();
builder.Logging.AddOpenTelemetry(x =>
{
    x.IncludeScopes = true;
    x.IncludeFormattedMessage = true;
});
builder.Services.AddOpenTelemetry().WithMetrics(x =>
{
    x.AddRuntimeInstrumentation().AddHttpClientInstrumentation().AddAspNetCoreInstrumentation().AddMeter(
        "Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Hosting.HttpRequestIn",
        "Microsoft.AspNetCore.Hosting.HttpRequestOut", "Microsoft.AspNetCore.Hosting.Server.Kestrel",
        "System.Net.Http", "API").ConfigureResource(resourceBuilder => resourceBuilder.AddService("HVO-API"));
}).WithTracing(x =>
{
    if (builder.Environment.IsDevelopment())
    {
        x.SetSampler<AlwaysOnSampler>();
    }

    x.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddQuartzInstrumentation().AddNpgsql()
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
        }

        if (endpoint is null || accessKey is null || secretKey is null)
        {
            return;
        }

        opts.WithEndpoint(endpoint)
            .WithCredentials(accessKey, secretKey)
            .WithSSL(false);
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
    return new OpenSearchClient(new ConnectionSettings(new Uri(openSearchUrl)));
});

builder.Services.AddTransient<AuthenticationHttpClient>(x =>
{
    var authority = builder.Configuration["Authority"];
    var realm = authority?[(authority.IndexOf("/realms/", StringComparison.Ordinal) + 8)..^1];
    var credentials = new ClientCredentialsFlow()
    {
        KeycloakUrl = authority?[..authority.IndexOf("/realms", StringComparison.Ordinal)],
        Realm = realm,
        ClientId = builder.Configuration["ClientId"],
        ClientSecret = builder.Configuration["ClientSecret"],
    };
    return AuthenticationHttpClientFactory.Create(credentials);
});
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

    o.UseSeeding((context, _) =>
    {
        var role = context.Set<ApplicationRole>().FirstOrDefault(x => x.Name == "Default_ApplicationRole");
        if (role is not null)
        {
            return;
        }

        context.Set<ApplicationRole>().Add(new ApplicationRole()
        {
            // shall not be renamable
            Name = "Default_ApplicationRole",
            Permissions =
            [
                new(identifier: "create_role"),
                new(identifier: "create_group")
            ],
        });
        context.SaveChanges();
    });
    o.UseAsyncSeeding(async (context, _, _) =>
    {
        var role = await context.Set<ApplicationRole>().FirstOrDefaultAsync(x => x.Name == "Default_ApplicationRole");
        if (role is not null)
        {
            return;
        }

        await context.Set<ApplicationRole>().AddAsync(new ApplicationRole()
        {
            // shall not be renamable
            Name = "Default_ApplicationRole",
            Permissions =
            [
                new(identifier: "create_role"),
                new(identifier: "create_group")
            ],
        });
        await context.SaveChangesAsync();
    });
    if (builder.Environment.IsDevelopment())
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
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        var partitionKey = context.Connection.RemoteIpAddress?.ToString() ?? "default";

        // This will not work if it's run inside of docker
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
            // Used for limiting the number of concurrent requests
            QueueLimit = queueLimit,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            Window = TimeSpan.FromSeconds(secondsPerInterval)
        });
    });
});
builder.Services.AddOpenApi();
builder.Services.AddQuartzServer(opts => opts.WaitForJobsToComplete = true);
builder.Services.AddAuthentication(options =>
{
    options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
}).AddCookie().AddOpenIdConnect(o =>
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
    options.Audience = "account";
    options.RequireHttpsMetadata =
        !builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing");
    options.TokenValidationParameters.RequireAudience = true;
    options.TokenValidationParameters.RequireExpirationTime = true;
    options.TokenValidationParameters.ValidateAudience = true;
    options.TokenValidationParameters.ValidateLifetime = true;
    options.TokenValidationParameters.ValidateIssuer = true;
    options.TokenValidationParameters.ValidateIssuerSigningKey = true;
    options.TokenValidationParameters.RequireSignedTokens = true;
});
builder.Services.AddAuthorizationBuilder()
    .SetDefaultPolicy(new AuthorizationPolicyBuilder()
        .AddAuthenticationSchemes(CookieAuthenticationDefaults.AuthenticationScheme,
            OpenIdConnectDefaults.AuthenticationScheme, JwtBearerDefaults.AuthenticationScheme)
        .RequireAuthenticatedUser().Build());

builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionRequirementPolicyProvider>();
builder.Services.AddSingleton<IAuthorizationHandler, PermissionRequirementHandler>();

builder.Services.AddMediatR(cfg =>
{
    cfg.MaxTypesClosing = 0;
    cfg.RegisterGenericHandlers = true;
    cfg.RegisterServicesFromAssembly(Assembly.GetExecutingAssembly());
});

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    await db.Database.MigrateAsync(cancellationToken: app.Lifetime.ApplicationStopping).ConfigureAwait(true);
    var os = scope.ServiceProvider.GetRequiredService<IOpenSearchClient>();
    string[] indices = ["templates", "protocols"];

    // Check if os is reachable
    var ping = await os.PingAsync(ct: app.Lifetime.ApplicationStopping).ConfigureAwait(true);
    if (!ping.IsValid)
    {
        // wait for the cluster to be ready
        await Task.Delay(20000, app.Lifetime.ApplicationStopping).ConfigureAwait(true);
        var ping2 = await os.PingAsync(ct: app.Lifetime.ApplicationStopping).ConfigureAwait(true);
        if (!ping2.IsValid)
        {
            throw new InvalidOperationException("OpenSearch is not reachable");
        }
    }

    await os.Indices.CreateAsync(indices[0], ct: app.Lifetime.ApplicationStopping).ConfigureAwait(true);
    // Create the protocls index mauallay because the mapping is to complex for the automapping
    var crateProtocolsIndex = await os.Indices.CreateAsync(indices[1], c => c
        .Map<ProtocolOwner>(m => m
            .Properties(p => p
                .Keyword(k => k.Name(n => n.Id))
                .Object<ProtocolModel>(o => o
                    .Name(n => n.ProtocolModel)
                    .Properties(pp => pp
                        .Keyword(k => k.Name(n => n.Id))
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
                                        .Nested<FilledElementHistory>(nh => nh
                                            .Name(nnnnn => nnnnn.History)
                                            .Properties(hp => hp
                                                .Text(t => t.Name(nnnnnn => nnnnnn.Value))
                                                .Boolean(b => b.Name(nnnnnn => nnnnnn.DeactivateMandatory))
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

app.UseForwardedHeaders();
// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
    app.UseDeveloperExceptionPage();
}
else
{
    //app.UseHsts();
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
