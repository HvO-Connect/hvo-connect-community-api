using API.Data;
using API.Filters;
using API.Services.WebStorage;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace API.Controllers;

public record WebStorageKeyResponse(string KeyId, string Key);

// Returns the key that the web app uses to encrypt its local database. The mobile apps do not need it.
[ApiController]
[Route("v1/web-storage-key")]
[Authorize]
[EncryptedRequest(Required = true)]
[SensitiveResponse]
public class WebStorageKeyController : ControllerBase
{
    private readonly IWebStorageKeyService _webStorageKeyService;
    private readonly ApplicationDbContext _dbContext;
    private readonly ILogger<WebStorageKeyController> _logger;

    public WebStorageKeyController(IWebStorageKeyService webStorageKeyService, ApplicationDbContext dbContext,
        ILogger<WebStorageKeyController> logger)
    {
        _webStorageKeyService = webStorageKeyService;
        _dbContext = dbContext;
        _logger = logger;
    }

    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<WebStorageKeyResponse>> GetWebStorageKey()
    {
        var userId = HttpContext.GetLoggedInUserId(_dbContext);
        // Removed users are not found here.
        if (userId == Guid.Empty || !await _dbContext.UserEntities.AnyAsync(x => x.Id == userId, HttpContext.RequestAborted))
        {
            return Unauthorized();
        }

        // The key is only sent encrypted.
        if (!EncryptedRequestFilter.WillEncryptResponse(HttpContext))
        {
            return BadRequest(new { Error = "Encrypted request required" });
        }

        if (!_webStorageKeyService.IsConfigured)
        {
            _logger.LogError("Web storage key requested, but WebStorageKey:MasterKey is not configured");
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        var material = await _webStorageKeyService.GetOrCreateAsync(userId, HttpContext.RequestAborted);
        return Ok(new WebStorageKeyResponse(material.KeyId.ToString(), Convert.ToBase64String(material.Key)));
    }
}
