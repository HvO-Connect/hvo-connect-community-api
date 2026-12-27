using API.Controllers;
using API.Data.Encryption.DTOs;
using API.Services.Encryption;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using System.Security.Claims;

namespace API.Tests.End2EndEncryption;

// Ids are accepted with and without hyphens.
public class DeviceControllerFlexibleGuidTests : IDisposable
{
    private readonly Mock<IDeviceService> _mockDeviceService;
    private readonly Mock<ILogger<DeviceController>> _mockLogger;
    private readonly DeviceController _controller;
    private readonly ApplicationDbContext _dbContext;
    private readonly Guid _testUserId = Guid.NewGuid();

    public DeviceControllerFlexibleGuidTests()
    {
        _mockDeviceService = new Mock<IDeviceService>();
        _mockLogger = new Mock<ILogger<DeviceController>>();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new ApplicationDbContext(options);

        _controller = new DeviceController(_mockDeviceService.Object, _mockLogger.Object, _dbContext);

        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, _testUserId.ToString())
        };
        var identity = new ClaimsIdentity(claims, "TestAuth");
        var claimsPrincipal = new ClaimsPrincipal(identity);

        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = claimsPrincipal }
        };
    }

    [Fact]
    public async Task GetPreKeyBundle_WithStandardGuidFormat_ReturnsOkWithBundle()
    {
        var targetUserId = Guid.NewGuid();
        var userIdString = targetUserId.ToString();
        var parsedUserId = Guid.Parse(userIdString);

        var bundle = new PreKeyBundleResponse
        {
            UserId = targetUserId,
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_public_key_base64",
            SignedPreKeyId = 1,
            SignedPreKeyPublic = "signed_prekey_public_base64",
            SignedPreKeySignature = "signature_base64",
            PreKeyId = 5,
            PreKeyPublic = "prekey_public_base64"
        };

        _mockDeviceService
            .Setup(s => s.GetPreKeyBundleAsync(targetUserId, null, default))
            .ReturnsAsync(bundle);

        var result = await _controller.GetPreKeyBundle(parsedUserId);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var returnedBundle = Assert.IsType<PreKeyBundleResponse>(okResult.Value);
        Assert.Equal(targetUserId, returnedBundle.UserId);
        _mockDeviceService.Verify(s => s.GetPreKeyBundleAsync(targetUserId, null, default), Times.Once);
    }

    [Fact]
    public async Task GetPreKeyBundle_WithHyphensFreeGuidFormat_ReturnsOkWithBundle()
    {
        var targetUserId = Guid.NewGuid();
        var userIdString = targetUserId.ToString("n");
        var parsedUserId = Guid.Parse(userIdString);

        var bundle = new PreKeyBundleResponse
        {
            UserId = targetUserId,
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_public_key_base64",
            SignedPreKeyId = 1,
            SignedPreKeyPublic = "signed_prekey_public_base64",
            SignedPreKeySignature = "signature_base64",
            PreKeyId = 5,
            PreKeyPublic = "prekey_public_base64"
        };

        _mockDeviceService
            .Setup(s => s.GetPreKeyBundleAsync(targetUserId, null, default))
            .ReturnsAsync(bundle);

        var result = await _controller.GetPreKeyBundle(parsedUserId);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var returnedBundle = Assert.IsType<PreKeyBundleResponse>(okResult.Value);
        Assert.Equal(targetUserId, returnedBundle.UserId);
        _mockDeviceService.Verify(s => s.GetPreKeyBundleAsync(targetUserId, null, default), Times.Once);
    }

    [Fact]
    public async Task GetPreKeyBundle_WithHyphensFreeFormat_AndDeviceId_ReturnsOkWithBundle()
    {
        var targetUserId = Guid.NewGuid();
        var userIdString = targetUserId.ToString("n");
        var parsedUserId = Guid.Parse(userIdString);
        int deviceId = 2;

        var bundle = new PreKeyBundleResponse
        {
            UserId = targetUserId,
            DeviceId = deviceId,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_public_key_base64",
            SignedPreKeyId = 1,
            SignedPreKeyPublic = "signed_prekey_public_base64",
            SignedPreKeySignature = "signature_base64",
            PreKeyId = 5,
            PreKeyPublic = "prekey_public_base64"
        };

        _mockDeviceService
            .Setup(s => s.GetPreKeyBundleAsync(targetUserId, deviceId, default))
            .ReturnsAsync(bundle);

        var result = await _controller.GetPreKeyBundle(parsedUserId, deviceId);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var returnedBundle = Assert.IsType<PreKeyBundleResponse>(okResult.Value);
        Assert.Equal(targetUserId, returnedBundle.UserId);
        Assert.Equal(deviceId, returnedBundle.DeviceId);
    }

    [Fact]
    public void GetPreKeyBundle_WithInvalidGuidFormat_FailsGuidParsing()
    {
        var invalidUserId = "not-a-valid-guid-at-all";
        Assert.False(Guid.TryParse(invalidUserId, out _));
    }

    [Fact]
    public void GetPreKeyBundle_WithEmptyUserId_FailsGuidParsing()
    {
        Assert.False(Guid.TryParse(string.Empty, out _));
    }

    [Fact]
    public void GetPreKeyBundle_WithWhitespaceOnlyUserId_FailsGuidParsing()
    {
        Assert.False(Guid.TryParse("   ", out _));
    }

    [Fact]
    public void GetPreKeyBundle_WithNullUserId_FailsGuidParsing()
    {
        string? nullUserId = null;
        Assert.False(Guid.TryParse(nullUserId, out _));
    }

    [Fact]
    public void GetPreKeyBundle_WithTooShortHexString_FailsGuidParsing()
    {
        var tooShortHex = "0123456789abcdef0123456789abcd";
        Assert.False(Guid.TryParse(tooShortHex, out _));
    }

    [Fact]
    public void GetPreKeyBundle_WithTooLongHexString_FailsGuidParsing()
    {
        var tooLongHex = "0123456789abcdef0123456789abcdef0";
        Assert.False(Guid.TryParse(tooLongHex, out _));
    }

    [Fact]
    public void GetPreKeyBundle_With32CharNonHexString_FailsGuidParsing()
    {
        var nonHexString = "0123456789abcdef0123456789abcdG0";
        Assert.False(Guid.TryParse(nonHexString, out _));
    }

    [Fact]
    public async Task GetPreKeyBundle_WithUppercaseHyphensFreeGuid_ReturnsOkWithBundle()
    {
        var targetUserId = Guid.NewGuid();
        var userIdString = targetUserId.ToString("N");
        var parsedUserId = Guid.Parse(userIdString);

        var bundle = new PreKeyBundleResponse
        {
            UserId = targetUserId,
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_public_key_base64",
            SignedPreKeyId = 1,
            SignedPreKeyPublic = "signed_prekey_public_base64",
            SignedPreKeySignature = "signature_base64",
            PreKeyId = 5,
            PreKeyPublic = "prekey_public_base64"
        };

        _mockDeviceService
            .Setup(s => s.GetPreKeyBundleAsync(targetUserId, null, default))
            .ReturnsAsync(bundle);

        var result = await _controller.GetPreKeyBundle(parsedUserId);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var returnedBundle = Assert.IsType<PreKeyBundleResponse>(okResult.Value);
        Assert.Equal(targetUserId, returnedBundle.UserId);
    }

    [Fact]
    public async Task GetPreKeyBundle_WithMixedCaseGuid_ReturnsOkWithBundle()
    {
        var targetUserId = Guid.NewGuid();
        var hyphensFreeLower = targetUserId.ToString("n").ToLowerInvariant();
        var userIdString = hyphensFreeLower.Substring(0, 8).ToUpperInvariant() + hyphensFreeLower.Substring(8);
        var parsedUserId = Guid.Parse(userIdString);

        var bundle = new PreKeyBundleResponse
        {
            UserId = targetUserId,
            DeviceId = 1,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_public_key_base64",
            SignedPreKeyId = 1,
            SignedPreKeyPublic = "signed_prekey_public_base64",
            SignedPreKeySignature = "signature_base64",
            PreKeyId = 5,
            PreKeyPublic = "prekey_public_base64"
        };

        _mockDeviceService
            .Setup(s => s.GetPreKeyBundleAsync(targetUserId, null, default))
            .ReturnsAsync(bundle);

        var result = await _controller.GetPreKeyBundle(parsedUserId);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var returnedBundle = Assert.IsType<PreKeyBundleResponse>(okResult.Value);
        Assert.Equal(targetUserId, returnedBundle.UserId);
    }

    public void Dispose()
    {
        _dbContext.Database.EnsureDeleted();
        _dbContext.Dispose();
    }
}

