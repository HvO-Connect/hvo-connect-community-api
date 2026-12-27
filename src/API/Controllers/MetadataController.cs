using API.Data;
using API.Jobs;
using API.Authorization;
using Asp.Versioning;
using HVO.Domain.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace API.Controllers;
[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/meta")]
public class MetadataController : ControllerBase
{
    private readonly IConfiguration _configuration;
    private readonly ApplicationDbContext _dbContext;
    private readonly HiOrgDataMigrationJob _hiOrgJob;

    public MetadataController(
        IConfiguration configuration,
        ApplicationDbContext dbContext,
        HiOrgDataMigrationJob hiOrgJob)
    {
        _configuration = configuration;
        _dbContext = dbContext;
        _hiOrgJob = hiOrgJob;
    }

    [HttpGet, Route("")]
    public IActionResult Get(HttpClient client)
    {
        var provider = _configuration["AuthProviderId"]
            ?.Trim().ToLowerInvariant();

        string? issuer;
        string? tokenUrl;
        string? logoutUrl;
        string? certsUrl;

        if (string.Equals(provider, "hiorg", StringComparison.Ordinal))
        {
            issuer = _configuration["Authority"];
            tokenUrl = _configuration["Auth:TokenUrl"];
            logoutUrl = _configuration["Auth:LogoutUrl"];
            certsUrl = _configuration["Auth:CertsUrl"];
        }
        else if (string.Equals(provider, "keycloak", StringComparison.Ordinal))
        {
            issuer = _configuration["Authority"];
            tokenUrl = _configuration["Auth:TokenUrl"] ?? (issuer is null ? null : issuer + "protocol/openid-connect/token");
            logoutUrl = _configuration["Auth:LogoutUrl"] ?? (issuer is null ? null : issuer + "protocol/openid-connect/logout");
            certsUrl = _configuration["Auth:CertsUrl"] ?? (issuer is null ? null : issuer + "protocol/openid-connect/certs");
        }
        else
        {
            return Problem("AUTH_PROVIDER_ID must be 'keycloak' or 'hiorg'.");
        }

        return Ok(new
        {
            AuthProviderId = provider,
            AuthUrl = tokenUrl,
            AuthIssuer = issuer,
            AuthClientId = _configuration["ClientId"],
            AuthLogoutUrl = logoutUrl,
            CertsUrl = certsUrl
        });
    }

    [HttpGet("appversion")]
    public IActionResult GetAppVersion([FromQuery] string appId, [FromQuery] string platform)
    {
        appId = (appId ?? "").Trim();
        platform = (platform ?? "").Trim().ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(appId))
        {
            return BadRequest(new { error = "appId is required" });
        }

        if (platform is not ("android" or "ios"))
        {
            return BadRequest(new { error = "platform must be android or ios" });
        }

        var baseKey = $"AppUpdate:{appId}:{platform}";
        var minBuild = _configuration.GetValue<int?>($"{baseKey}:MinBuild");
        var minVersion = _configuration.GetValue<string?>($"{baseKey}:MinVersion");
        var storeUrl = _configuration.GetValue<string?>($"{baseKey}:StoreUrl");
        var earlyAccessUrl = _configuration.GetValue<string?>($"{baseKey}:EarlyAccessUrl");
        // Applies to the whole server, not to a single platform.
        var earlyAccess = _configuration.GetValue<bool>("AppUpdate:EarlyAccess");

        if (minBuild is null || string.IsNullOrWhiteSpace(minVersion) || string.IsNullOrWhiteSpace(storeUrl))
        {
            return NotFound();
        }

        return Ok(new { minBuild, minVersion, storeUrl, earlyAccess, earlyAccessUrl });
    }

    [HttpGet, Route("ready")]
        public IActionResult Liveness()
        {
            return NoContent();
        }

    [HttpPost("connect"), Authorize]
    public async Task<IActionResult> Connect([FromBody] AuthProviderConnectRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return BadRequest(new { error = "refresh_token is required" });
        }

        var provider = _configuration["AuthProviderId"]?.Trim().ToLowerInvariant();
        if (!string.Equals(provider, "hiorg", StringComparison.Ordinal))
        {
            return BadRequest(new { error = "auth provider must be hiorg" });
        }

        var providerId = provider ?? "hiorg";

        var exists = await _dbContext.AuthProviderTokens
            .AsNoTracking()
            .AnyAsync(x => x.ProviderId == providerId, cancellationToken)
            .ConfigureAwait(false);
        if (exists)
        {
            return Conflict(new { error = "auth provider token already exists" });
        }

        var tokenEntry = new AuthProviderToken
        {
            Id = Guid.NewGuid(),
            ProviderId = providerId,
            RefreshToken = request.RefreshToken,
            AccessToken = request.AccessToken,
        };

        if (request.ExpiresInSeconds.HasValue)
        {
            tokenEntry.AccessTokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(request.ExpiresInSeconds.Value - 60);
        }

        await _dbContext.AuthProviderTokens.AddAsync(tokenEntry, cancellationToken).ConfigureAwait(false);
        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // Loads the users right away.
        try
        {
            await _hiOrgJob.Execute(new SimpleJobContext(), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Job execution failed: {ex.Message}");
        }

        return Ok(new { ok = true });
    }

    [HttpPost("connect/reconnect"), Authorize, PermissionRequirement(PermissionIdentifiers.ManageGroup)]
    public async Task<IActionResult> ConnectWithManageGroup([FromBody] AuthProviderConnectRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return BadRequest(new { error = "refresh_token is required" });
        }

        var provider = _configuration["AuthProviderId"]?.Trim().ToLowerInvariant();
        if (!string.Equals(provider, "hiorg", StringComparison.Ordinal))
        {
            return BadRequest(new { error = "auth provider must be hiorg" });
        }

        var providerId = provider ?? "hiorg";

        var tokenEntry = await _dbContext.AuthProviderTokens
            .FirstOrDefaultAsync(x => x.ProviderId == providerId, cancellationToken)
            .ConfigureAwait(false);

        var replaced = tokenEntry is not null;
        if (tokenEntry is null)
        {
            tokenEntry = new AuthProviderToken
            {
                Id = Guid.NewGuid(),
                ProviderId = providerId,
            };

            await _dbContext.AuthProviderTokens.AddAsync(tokenEntry, cancellationToken).ConfigureAwait(false);
        }

        tokenEntry.RefreshToken = request.RefreshToken;
        tokenEntry.AccessToken = request.AccessToken;
        tokenEntry.AccessTokenExpiresAt = null;

        if (request.ExpiresInSeconds.HasValue)
        {
            tokenEntry.AccessTokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(request.ExpiresInSeconds.Value - 60);
        }

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await _hiOrgJob.Execute(new SimpleJobContext(), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Job execution failed: {ex.Message}");
        }

        return Ok(new { ok = true });
    }

    [HttpGet("configure-hiorg")]
    public async Task<IActionResult> ConfigureHiOrgStatus()
    {
        var provider = _configuration["AuthProviderId"]?.Trim().ToLowerInvariant();
        if (!string.Equals(provider, "hiorg", StringComparison.Ordinal))
        {
            return NotFound(new { error = "HiOrg not configured as auth provider" });
        }

        var isConfigured = await _dbContext.UserEntities
            .AsNoTracking()
            .AnyAsync(x => x.AuthProvider == provider,
                cancellationToken: HttpContext.RequestAborted);

        return Ok(new
        {
            configured = isConfigured,
            hiorgV2 = new
            {
                clientId = _configuration["ClientId"]
            }
        });
    }

    public sealed record AuthProviderConnectRequest(
        string RefreshToken,
        string? AccessToken,
        int? ExpiresInSeconds);
}
