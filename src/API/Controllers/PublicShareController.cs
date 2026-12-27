using API.Services.Sharing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace API.Controllers;

public sealed record ShareMetaResponse(string Salt, int Iterations);

public sealed record ShareDownloadRequest(string? Verifier);

// The only endpoints without a login or our own encryption. The PDF itself is encrypted with a key from the code.
// Every error looks the same (404), see ProtocolShareService.
[ApiController]
[AllowAnonymous]
[EnableCors(ProtocolSharingSetup.ViewerCorsPolicy)]
[EnableRateLimiting(ProtocolSharingSetup.PublicRateLimitPolicy)]
[Route("s")]
public sealed class PublicShareController : ControllerBase
{
    private readonly ProtocolShareService _shares;

    public PublicShareController(ProtocolShareService shares)
    {
        _shares = shares;
    }

    // Empty answers, because the default errors contain details.
    private static ContentResult Empty(int statusCode) => new() { StatusCode = statusCode };

    [HttpGet("{shortId}/meta")]
    public async Task<IActionResult> Meta([FromRoute] string shortId, CancellationToken ct)
    {
        if (!_shares.IsEnabled)
            return Empty(StatusCodes.Status404NotFound);

        var meta = await _shares.GetMetaAsync(shortId, ct);
        Response.Headers.CacheControl = "no-store";
        return Ok(new ShareMetaResponse(Convert.ToBase64String(meta.Salt), meta.Iterations));
    }

    [HttpPost("{shortId}/download")]
    public async Task<IActionResult> Download([FromRoute] string shortId, [FromBody] ShareDownloadRequest request,
        CancellationToken ct)
    {
        if (!_shares.IsEnabled)
            return Empty(StatusCodes.Status404NotFound);

        var result = await _shares.DownloadAsync(shortId, request.Verifier, HttpContext.Connection.RemoteIpAddress?.ToString(),
            Request.Headers.UserAgent.ToString(), ct);

        Response.Headers.CacheControl = "no-store";
        switch (result.Status)
        {
            case DownloadStatus.Ok:
                Response.Headers["X-Share-Remaining"] = result.RemainingDownloads.ToString(System.Globalization.CultureInfo.InvariantCulture);
                Response.Headers["X-Share-Expires"] = result.ExpiresAt!.Value.ToString("O");
                return File(result.Content!, "application/octet-stream");
            case DownloadStatus.RateLimited:
                Response.Headers.RetryAfter = "60";
                return Empty(StatusCodes.Status429TooManyRequests);
            case DownloadStatus.StorageError:
                return Empty(StatusCodes.Status503ServiceUnavailable);
            default:
                return Empty(StatusCodes.Status404NotFound);
        }
    }
}
