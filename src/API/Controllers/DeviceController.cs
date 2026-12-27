using API.Data.Encryption.DTOs;
using API.Services.Encryption;
using API.Data;
using API.Data.Encryption;
using API.Filters;
using API.Services.Encryption.Impl;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace API.Controllers;
[ApiController]
[Route("v1/[controller]")]
[Authorize]
[EncryptedRequest(Required = false)]
[E2eeBinaryRequest]
public class DeviceController : ControllerBase
{
    private readonly IDeviceService _deviceService;
    private readonly ILogger<DeviceController> _logger;
    private readonly ApplicationDbContext _dbContext;

    public DeviceController(IDeviceService deviceService, ILogger<DeviceController> logger, ApplicationDbContext dbContext)
    {
        _deviceService = deviceService;
        _logger = logger;
        _dbContext = dbContext;
    }
    [HttpPost("register")]
    public async Task<ActionResult<RegisterDeviceResponse>> RegisterDevice([FromBody] RegisterDeviceRequest request)
    {
        var userId = GetCurrentUserId();
        if (userId == null) return Unauthorized();
        try
        {
            var result = await _deviceService.RegisterDeviceAsync(userId.Value, request);
            return Ok(result);
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning("RegisterDevice bad request for userId={UserId}: {Message}", userId, ex.Message);
            return BadRequest(new { Error = ex.Message, Details = "Ensure all keys are real cryptographic values, not placeholders. Re-initialize the E2EE store on the client." });
        }
    }
    [HttpDelete("{deviceId:guid}")]
    public async Task<IActionResult> DeleteDevice(Guid deviceId)
    {
        var userId = GetCurrentUserId();
        if (userId == null) return Unauthorized();
        var result = await _deviceService.DeleteDeviceAsync(userId.Value, deviceId);
        if (!result) return NotFound();
        return NoContent();
    }
    [HttpGet]
    public async Task<ActionResult<IList<DeviceSummary>>> GetMyDevices()
    {
        var userId = GetCurrentUserId();
        if (userId == null) return Unauthorized();
        var devices = await _deviceService.GetUserDevicesAsync(userId.Value);
        return Ok(devices);
    }
    [HttpGet("prekeys/{userId:guid}")]
    public async Task<ActionResult<PreKeyBundleResponse>> GetPreKeyBundle(Guid userId, [FromQuery] int? deviceId = null)
    {
        var currentUserId = GetCurrentUserId();
        if (currentUserId == null) return Unauthorized();

        var bundle = await _deviceService.GetPreKeyBundleAsync(userId, deviceId);
        if (bundle == null) return NotFound();
        return Ok(bundle);
    }
    [HttpPost("prekeys/replenish")]
    public async Task<ActionResult<int>> ReplenishPreKeys([FromBody] ReplenishPreKeysRequest request)
    {
        var userId = GetCurrentUserId();
        if (userId == null) return Unauthorized();
        var count = await _deviceService.ReplenishPreKeysAsync(userId.Value, request);
        return Ok(count);
    }
    [HttpGet("{deviceId:guid}/prekeys/count")]
    public async Task<ActionResult<int>> GetPreKeyCount(Guid deviceId)
    {
        var userId = GetCurrentUserId();
        if (userId == null) return Unauthorized();
        var count = await _deviceService.GetAvailablePreKeyCountAsync(deviceId);
        return Ok(count);
    }

    // Shows whether the registered devices of the user have valid keys. Helps to find encryption problems.
    [HttpGet("e2ee-status")]
    public async Task<IActionResult> GetE2eeStatus()
    {
        var userId = GetCurrentUserId();
        if (userId == null) return Unauthorized();

        var rawDevices = await _dbContext.Devices
            .AsNoTracking()
            .Where(d => d.UserId == userId.Value && d.IsActive)
            .Select(d => new
            {
                d.Id,
                d.DeviceId,
                d.DeviceName,
                d.CreatedAt,
                d.IdentityPublicKey,
                d.SignedPreKeyPublic,
                d.SignedPreKeySignature,
                AvailablePreKeys = d.PreKeys.Count(p => !p.IsUsed)
            })
            .ToListAsync();

        var devices = rawDevices.Select(d => new
        {
            d.Id,
            d.DeviceId,
            d.DeviceName,
            d.CreatedAt,
            HasPlaceholderKeys =
                SignalKeyMaterialValidator.IsPlaceholder(d.IdentityPublicKey) ||
                SignalKeyMaterialValidator.IsPlaceholder(d.SignedPreKeyPublic) ||
                SignalKeyMaterialValidator.IsPlaceholder(d.SignedPreKeySignature),
            HasNonBase64Keys =
                !SignalKeyMaterialValidator.TryDecodeBase64(d.IdentityPublicKey, out _) ||
                !SignalKeyMaterialValidator.TryDecodeBase64(d.SignedPreKeyPublic, out _) ||
                !SignalKeyMaterialValidator.TryDecodeBase64(d.SignedPreKeySignature, out _),
            d.AvailablePreKeys,
        }).ToList();

        var allOk = devices.All(d => !d.HasPlaceholderKeys && !d.HasNonBase64Keys);
        return Ok(new
        {
            UserId = userId.Value,
            DeviceCount = devices.Count,
            AllDevicesHaveRealKeys = allOk,
            Devices = devices,
            Message = allOk
                ? "All devices are properly registered with cryptographic key material."
                : "One or more devices contain placeholder or malformed key material. Re-initialize the E2EE store on the client, delete affected devices and re-register."
        });
    }

    private Guid? GetCurrentUserId()
    {
        var mapped = HttpContext.GetLoggedInUserId(_dbContext);
        return mapped == Guid.Empty ? null : mapped;
    }
}
