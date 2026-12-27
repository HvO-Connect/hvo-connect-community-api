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

public class DeviceControllerTests : IDisposable
{
    private readonly Mock<IDeviceService> _mockDeviceService;
    private readonly DeviceController _controller;
    private readonly ApplicationDbContext _dbContext;
    private readonly Guid _testUserId = Guid.NewGuid();

    public DeviceControllerTests()
    {
        _mockDeviceService = new Mock<IDeviceService>();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new ApplicationDbContext(options);

        _controller = new DeviceController(_mockDeviceService.Object, new Mock<ILogger<DeviceController>>().Object, _dbContext);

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
    public async Task RegisterDevice_WithValidRequest_ReturnsOkWithResponse()
    {
        var request = new RegisterDeviceRequest
        {
            DeviceId = 1,
            DeviceName = "Test Device",
            RegistrationId = 12345,
            IdentityPublicKey = "identity_public_key_base64",
            SignedPreKey = new SignedPreKeyRequest
            {
                KeyId = 1,
                PublicKey = "signed_prekey_public_base64",
                Signature = "signature_base64"
            },
            PreKeys = new List<PreKeyRequest>
            {
                new PreKeyRequest { KeyId = 1, PublicKey = "prekey1_public_base64" },
                new PreKeyRequest { KeyId = 2, PublicKey = "prekey2_public_base64" }
            }
        };

        var expectedResponse = new RegisterDeviceResponse
        {
            Id = Guid.NewGuid(),
            DeviceId = request.DeviceId,
            PreKeysStored = 2,
            RegisteredAt = DateTimeOffset.UtcNow
        };

        _mockDeviceService
            .Setup(s => s.RegisterDeviceAsync(_testUserId, request, default))
            .ReturnsAsync(expectedResponse);

        var result = await _controller.RegisterDevice(request);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var response = Assert.IsType<RegisterDeviceResponse>(okResult.Value);
        Assert.Equal(expectedResponse.DeviceId, response.DeviceId);
        Assert.Equal(expectedResponse.PreKeysStored, response.PreKeysStored);
        _mockDeviceService.Verify(s => s.RegisterDeviceAsync(_testUserId, request, default), Times.Once);
    }

    [Fact]
    public async Task RegisterDevice_WithoutAuthentication_ReturnsUnauthorized()
    {
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal() }
        };

        var request = new RegisterDeviceRequest
        {
            DeviceId = 1,
            DeviceName = "Test Device",
            RegistrationId = 12345,
            IdentityPublicKey = "identity_public_key_base64",
            SignedPreKey = new SignedPreKeyRequest
            {
                KeyId = 1,
                PublicKey = "signed_prekey_public_base64",
                Signature = "signature_base64"
            },
            PreKeys = new List<PreKeyRequest>()
        };

        var result = await _controller.RegisterDevice(request);

        Assert.IsType<UnauthorizedResult>(result.Result);
        _mockDeviceService.Verify(s => s.RegisterDeviceAsync(It.IsAny<Guid>(), It.IsAny<RegisterDeviceRequest>(), default), Times.Never);
    }

    [Fact]
    public async Task DeleteDevice_WithValidDeviceId_ReturnsNoContent()
    {
        var deviceId = Guid.NewGuid();
        _mockDeviceService
            .Setup(s => s.DeleteDeviceAsync(_testUserId, deviceId, default))
            .ReturnsAsync(true);

        var result = await _controller.DeleteDevice(deviceId);

        Assert.IsType<NoContentResult>(result);
        _mockDeviceService.Verify(s => s.DeleteDeviceAsync(_testUserId, deviceId, default), Times.Once);
    }

    [Fact]
    public async Task DeleteDevice_WithNonExistentDeviceId_ReturnsNotFound()
    {
        var deviceId = Guid.NewGuid();
        _mockDeviceService
            .Setup(s => s.DeleteDeviceAsync(_testUserId, deviceId, default))
            .ReturnsAsync(false);

        var result = await _controller.DeleteDevice(deviceId);

        Assert.IsType<NotFoundResult>(result);
        _mockDeviceService.Verify(s => s.DeleteDeviceAsync(_testUserId, deviceId, default), Times.Once);
    }

    [Fact]
    public async Task DeleteDevice_WithoutAuthentication_ReturnsUnauthorized()
    {
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal() }
        };
        var deviceId = Guid.NewGuid();

        var result = await _controller.DeleteDevice(deviceId);

        Assert.IsType<UnauthorizedResult>(result);
        _mockDeviceService.Verify(s => s.DeleteDeviceAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), default), Times.Never);
    }

    [Fact]
    public async Task GetMyDevices_WithAuthentication_ReturnsOkWithDeviceList()
    {
        var devices = new List<DeviceSummary>
        {
            new DeviceSummary
            {
                Id = Guid.NewGuid(),
                DeviceId = 1,
                DeviceName = "Device 1",
                RegisteredAt = DateTimeOffset.UtcNow.AddDays(-5),
                LastActivityAt = DateTimeOffset.UtcNow,
                IsActive = true,
                AvailablePreKeys = 50
            },
            new DeviceSummary
            {
                Id = Guid.NewGuid(),
                DeviceId = 2,
                DeviceName = "Device 2",
                RegisteredAt = DateTimeOffset.UtcNow.AddDays(-10),
                LastActivityAt = DateTimeOffset.UtcNow.AddDays(-1),
                IsActive = true,
                AvailablePreKeys = 25
            }
        };

        _mockDeviceService
            .Setup(s => s.GetUserDevicesAsync(_testUserId, default))
            .ReturnsAsync(devices);

        var result = await _controller.GetMyDevices();

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var returnedDevices = Assert.IsAssignableFrom<IList<DeviceSummary>>(okResult.Value);
        Assert.Equal(2, returnedDevices.Count);
        _mockDeviceService.Verify(s => s.GetUserDevicesAsync(_testUserId, default), Times.Once);
    }

    [Fact]
    public async Task GetMyDevices_WithNoDevices_ReturnsEmptyList()
    {
        _mockDeviceService
            .Setup(s => s.GetUserDevicesAsync(_testUserId, default))
            .ReturnsAsync(new List<DeviceSummary>());

        var result = await _controller.GetMyDevices();

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var returnedDevices = Assert.IsAssignableFrom<IList<DeviceSummary>>(okResult.Value);
        Assert.Empty(returnedDevices);
    }

    [Fact]
    public async Task GetPreKeyBundle_WithValidUserId_ReturnsOkWithBundle()
    {
        var targetUserId = Guid.NewGuid();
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
            .Setup(s => s.GetPreKeyBundleAsync(targetUserId, (int?)null, default))
            .ReturnsAsync(bundle);

        var result = await _controller.GetPreKeyBundle(targetUserId);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var returnedBundle = Assert.IsType<PreKeyBundleResponse>(okResult.Value);
        Assert.Equal(targetUserId, returnedBundle.UserId);
        Assert.Equal(bundle.DeviceId, returnedBundle.DeviceId);
        Assert.NotNull(returnedBundle.PreKeyId);
    }

    [Fact]
    public async Task GetPreKeyBundle_WithSpecificDeviceId_ReturnsOkWithBundle()
    {
        var targetUserId = Guid.NewGuid();
        int specificDeviceId = 2;
        var bundle = new PreKeyBundleResponse
        {
            UserId = targetUserId,
            DeviceId = specificDeviceId,
            RegistrationId = 12345,
            IdentityPublicKey = "identity_public_key_base64",
            SignedPreKeyId = 1,
            SignedPreKeyPublic = "signed_prekey_public_base64",
            SignedPreKeySignature = "signature_base64",
            PreKeyId = 10,
            PreKeyPublic = "prekey_public_base64"
        };

        _mockDeviceService
            .Setup(s => s.GetPreKeyBundleAsync(targetUserId, (int?)specificDeviceId, default))
            .ReturnsAsync(bundle);

        var result = await _controller.GetPreKeyBundle(targetUserId, specificDeviceId);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var returnedBundle = Assert.IsType<PreKeyBundleResponse>(okResult.Value);
        Assert.Equal(specificDeviceId, returnedBundle.DeviceId);
    }

    [Fact]
    public async Task GetPreKeyBundle_WithNonExistentUser_ReturnsNotFound()
    {
        var targetUserId = Guid.NewGuid();
        _mockDeviceService
            .Setup(s => s.GetPreKeyBundleAsync(targetUserId, null, default))
            .ReturnsAsync((PreKeyBundleResponse?)null);

        var result = await _controller.GetPreKeyBundle(targetUserId);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task ReplenishPreKeys_WithValidRequest_ReturnsOkWithCount()
    {
        var deviceId = Guid.NewGuid();
        var request = new ReplenishPreKeysRequest
        {
            DeviceId = deviceId,
            PreKeys = new List<PreKeyRequest>
            {
                new PreKeyRequest { KeyId = 100, PublicKey = "prekey100_public_base64" },
                new PreKeyRequest { KeyId = 101, PublicKey = "prekey101_public_base64" },
                new PreKeyRequest { KeyId = 102, PublicKey = "prekey102_public_base64" }
            }
        };

        _mockDeviceService
            .Setup(s => s.ReplenishPreKeysAsync(_testUserId, request, default))
            .ReturnsAsync(3);

        var result = await _controller.ReplenishPreKeys(request);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var count = Assert.IsType<int>(okResult.Value);
        Assert.Equal(3, count);
        _mockDeviceService.Verify(s => s.ReplenishPreKeysAsync(_testUserId, request, default), Times.Once);
    }

    [Fact]
    public async Task ReplenishPreKeys_WithDuplicateKeys_ReturnsZero()
    {
        var deviceId = Guid.NewGuid();
        var request = new ReplenishPreKeysRequest
        {
            DeviceId = deviceId,
            PreKeys = new List<PreKeyRequest>
            {
                new PreKeyRequest { KeyId = 1, PublicKey = "prekey1_public_base64" }
            }
        };

        _mockDeviceService
            .Setup(s => s.ReplenishPreKeysAsync(_testUserId, request, default))
            .ReturnsAsync(0);

        var result = await _controller.ReplenishPreKeys(request);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var count = Assert.IsType<int>(okResult.Value);
        Assert.Equal(0, count);
    }

    [Fact]
    public async Task GetPreKeyCount_WithValidDeviceId_ReturnsOkWithCount()
    {
        var deviceId = Guid.NewGuid();
        _mockDeviceService
            .Setup(s => s.GetAvailablePreKeyCountAsync(deviceId, default))
            .ReturnsAsync(42);

        var result = await _controller.GetPreKeyCount(deviceId);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var count = Assert.IsType<int>(okResult.Value);
        Assert.Equal(42, count);
    }

    [Fact]
    public async Task GetPreKeyCount_WithNoAvailableKeys_ReturnsZero()
    {
        var deviceId = Guid.NewGuid();
        _mockDeviceService
            .Setup(s => s.GetAvailablePreKeyCountAsync(deviceId, default))
            .ReturnsAsync(0);

        var result = await _controller.GetPreKeyCount(deviceId);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var count = Assert.IsType<int>(okResult.Value);
        Assert.Equal(0, count);
    }

    public void Dispose()
    {
        _dbContext.Database.EnsureDeleted();
        _dbContext.Dispose();
    }
}

