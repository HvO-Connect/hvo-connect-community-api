using API.Data.Encryption;
using API.Data.Encryption.DTOs;
using API.Services.Encryption;
using API.Services.Encryption.DoubleRatchet;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace API.Tests.End2EndEncryption;

public class EncryptionValidationTests
{
    private readonly Mock<ISessionService> _sessionServiceMock;
    private readonly Mock<IDeviceService> _deviceServiceMock;
    private readonly Mock<IDoubleRatchetService> _doubleRatchetMock;
    private readonly Mock<ILogger<EncryptionService>> _loggerMock;
    private readonly ApplicationDbContext _dbContext;
    private readonly EncryptionService _service;

    public EncryptionValidationTests()
    {
        _sessionServiceMock = new Mock<ISessionService>();
        _deviceServiceMock = new Mock<IDeviceService>();
        _doubleRatchetMock = new Mock<IDoubleRatchetService>();
        _loggerMock = new Mock<ILogger<EncryptionService>>();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new ApplicationDbContext(options);

        _service = new EncryptionService(
            _dbContext,
            _sessionServiceMock.Object,
            _deviceServiceMock.Object,
            _doubleRatchetMock.Object,
            _loggerMock.Object,
            new API.Services.Encryption.SessionLockManager());
    }

    [Theory]
    [InlineData(4)]
    [InlineData(99)]
    public void ValidateEncryptionState_Case2_InvalidMessageType_ThrowsEncryptionValidationException(int invalidType)
    {
        var context = new EncryptionContext
        {
            Operation = "decrypt",
            MessageType = invalidType,
            HasSession = true,
            IsDraSession = true,
            HasServerDevice = true
        };

        var ex = Assert.Throws<EncryptionValidationException>(() => EncryptionService.ValidateEncryptionState(context));
        Assert.Contains($"Unsupported messageType={invalidType}", ex.Message);
    }

    [Fact]
    public void ValidateEncryptionState_Case3_DecryptNormalWithoutSession_ThrowsEncryptionValidationException()
    {
        var context = new EncryptionContext
        {
            Operation = "decrypt",
            MessageType = 2, // Normal message
            HasSession = false,
            IsDraSession = false,
            HasServerDevice = true
        };

        var ex = Assert.Throws<EncryptionValidationException>(() => EncryptionService.ValidateEncryptionState(context));
        Assert.Contains("no active DRA session exists", ex.Message);
    }

    [Fact]
    public void ValidateEncryptionState_Case1_Base64PayloadInDraSession_ThrowsEncryptionValidationException()
    {
        var context = new EncryptionContext
        {
            Operation = "encrypt",
            MessageType = 2,
            HasSession = true,
            IsDraSession = true,
            IsBase64Payload = true,
            HasServerDevice = true
        };

        var ex = Assert.Throws<EncryptionValidationException>(() => EncryptionService.ValidateEncryptionState(context));
        Assert.Contains("Base64 payload detected for an active DRA session", ex.Message);
    }

    [Fact]
    public void ValidateEncryptionState_Case5_ChainKeyRotationFailed_ThrowsEncryptionValidationException()
    {
        var context = new EncryptionContext
        {
            Operation = "decrypt",
            MessageType = 2,
            HasSession = true,
            IsDraSession = true,
            ChainKeyRotationAttempted = true,
            ChainKeyRotationSucceeded = false,
            HasServerDevice = true
        };

        var ex = Assert.Throws<EncryptionValidationException>(() => EncryptionService.ValidateEncryptionState(context));
        Assert.Contains("chain-key rotation failed", ex.Message);
    }

    [Fact]
    public void ValidateEncryptionState_ValidPreKeyMessage_DoesNotThrow()
    {
        var context = new EncryptionContext
        {
            Operation = "decrypt",
            MessageType = 1, // First message
            HasSession = false, // Allowed for the first message
            IsDraSession = false,
            HasServerDevice = true
        };

        EncryptionService.ValidateEncryptionState(context);
    }

    [Fact]
    public void ValidateEncryptionState_ValidNormalMessage_DoesNotThrow()
    {
        var context = new EncryptionContext
        {
            Operation = "decrypt",
            MessageType = 2, // Normal message
            HasSession = true,
            IsDraSession = true,
            HasServerDevice = true
        };

        EncryptionService.ValidateEncryptionState(context);
    }

    [Fact]
    public void ValidateEncryptionState_ValidPreKeyWhisperMessage_DoesNotThrow()
    {
        var context = new EncryptionContext
        {
            Operation = "decrypt",
            MessageType = 3, // First message, Signal format
            HasSession = false, // Allowed for the first message
            IsDraSession = false,
            HasServerDevice = true
        };

        EncryptionService.ValidateEncryptionState(context);
    }
}
