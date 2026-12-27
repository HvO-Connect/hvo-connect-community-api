using API.Data;
using API.Filters;
using API.RequestTypes;
using API.Services;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace API.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/user/notification-settings")]
[EncryptedRequest(Required = true)]
public class NotificationSettingsController : ControllerBase
{
    private readonly ApplicationDbContext _dbContext;
    private readonly NotificationService _notificationService;
    private readonly ILogger<NotificationSettingsController> _logger;

    public NotificationSettingsController(
        ApplicationDbContext dbContext,
        NotificationService notificationService,
        ILogger<NotificationSettingsController> logger)
    {
        _dbContext = dbContext;
        _notificationService = notificationService;
        _logger = logger;
    }

    [HttpGet, Authorize]
    public async Task<ActionResult<NotificationSettingsDto>> Get()
    {
        var getLoggedInUserResult = await this.HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!getLoggedInUserResult.IsSuccessful)
            return getLoggedInUserResult.Error switch
            {
                ApiContextExtensions.ErrorCodes.NotFound => NotFound("User not found"),
                ApiContextExtensions.ErrorCodes.Unauthorized => Unauthorized(),
                _ => Problem("Unable to resolve user", statusCode: 500)
            };

        var user = getLoggedInUserResult.Value;

        var settings = await _dbContext.UserNotificationSettings.FirstOrDefaultAsync(s => s.UserId == user.Id);
        if (settings == null)
        {
            return Ok(new NotificationSettingsDto
            {
                Email = user.Email,
                SentEmailIfProtocolWasAccepted = false,
                SentEmailIfProtocolWasDeclined = false,
                SentEmailIfProtocolIsTooLongInStateDraft = false,
                Language = null,
                DiveraKey = null
            });
        }

        return Ok(new NotificationSettingsDto
        {
            Email = string.IsNullOrWhiteSpace(settings.Email) ? user.Email : settings.Email,
            SentEmailIfProtocolWasAccepted = settings.SentEmailIfProtocolWasAccepted,
            SentEmailIfProtocolWasDeclined = settings.SentEmailIfProtocolWasDeclined,
            SentEmailIfProtocolIsTooLongInStateDraft = settings.SentEmailIfProtocolIsTooLongInStateDraft,
            Language = settings.Language,
            DiveraKey = settings.DiveraKey
        });
    }

    [HttpGet("divera-key"), Authorize, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<string?>> GetDiveraKey()
    {
        var getLoggedInUserResult = await this.HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!getLoggedInUserResult.IsSuccessful)
            return getLoggedInUserResult.Error switch
            {
                ApiContextExtensions.ErrorCodes.NotFound => NotFound("User not found"),
                ApiContextExtensions.ErrorCodes.Unauthorized => Unauthorized(),
                _ => Problem("Unable to resolve user", statusCode: 500)
            };

        var user = getLoggedInUserResult.Value;

        var settings = await _dbContext.UserNotificationSettings.FirstOrDefaultAsync(s => s.UserId == user.Id);
        if (settings == null)
            return Ok((string?)null);

        return Ok(settings.DiveraKey);
    }

    [HttpPut, Authorize]
    public async Task<IActionResult> Put([FromBody] NotificationSettingsDto dto)
    {
        var getLoggedInUserResult = await this.HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!getLoggedInUserResult.IsSuccessful)
            return getLoggedInUserResult.Error switch
            {
                ApiContextExtensions.ErrorCodes.NotFound => NotFound("User not found"),
                ApiContextExtensions.ErrorCodes.Unauthorized => Unauthorized(),
                _ => Problem("Unable to resolve user", statusCode: 500)
            };

        var user = getLoggedInUserResult.Value;

        var settings = await _dbContext.UserNotificationSettings.FirstOrDefaultAsync(s => s.UserId == user.Id);
        var emailToStore = string.IsNullOrWhiteSpace(dto.Email) ? user.Email : dto.Email;
        string? langToStore = dto.Language;
        string? diveraKeyToStore = dto.DiveraKey;
        if (settings == null)
        {
            settings = new UserNotificationSetting
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                Email = emailToStore,
                Language = langToStore,
                DiveraKey = diveraKeyToStore,
                SentEmailIfProtocolWasAccepted = dto.SentEmailIfProtocolWasAccepted,
                SentEmailIfProtocolWasDeclined = dto.SentEmailIfProtocolWasDeclined,
                SentEmailIfProtocolIsTooLongInStateDraft = dto.SentEmailIfProtocolIsTooLongInStateDraft
            };
            _dbContext.UserNotificationSettings.Add(settings);
        }
        else
        {
            settings.Email = emailToStore;
            settings.Language = langToStore ?? settings.Language;
            settings.DiveraKey = diveraKeyToStore ?? settings.DiveraKey;
            settings.SentEmailIfProtocolWasAccepted = dto.SentEmailIfProtocolWasAccepted;
            settings.SentEmailIfProtocolWasDeclined = dto.SentEmailIfProtocolWasDeclined;
            settings.SentEmailIfProtocolIsTooLongInStateDraft = dto.SentEmailIfProtocolIsTooLongInStateDraft;
            _dbContext.UserNotificationSettings.Update(settings);
        }

        await _dbContext.SaveChangesAsync();
        return NoContent();
    }

    [HttpPost("test-email"), Authorize]
    public async Task<IActionResult> SendTestEmail(CancellationToken ct)
    {
        var getLoggedInUserResult = await this.HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!getLoggedInUserResult.IsSuccessful)
            return getLoggedInUserResult.Error switch
            {
                ApiContextExtensions.ErrorCodes.NotFound => NotFound("User not found"),
                ApiContextExtensions.ErrorCodes.Unauthorized => Unauthorized(),
                _ => Problem("Unable to resolve user", statusCode: 500)
            };

        var user = getLoggedInUserResult.Value;
        var settings = await _dbContext.UserNotificationSettings.FirstOrDefaultAsync(s => s.UserId == user.Id, ct);

        var to = settings?.Email ?? user.Email;
        if (string.IsNullOrWhiteSpace(to))
        {
            _logger.LogDebug("Test email requested by user {UserId}, but no email address is set", user.Id);
            return UnprocessableEntity(new { code = "no_email_configured" });
        }

        try
        {
            await _notificationService.SendTestEmailAsync(user, settings, ct);
            _logger.LogDebug("Test email sent to user {UserId}", user.Id);
            return Ok();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Test email could not be sent to user {UserId}", user.Id);
            return StatusCode(502, new { code = "smtp_error" });
        }
    }
}
