using System.Net;
using System.Text;
using API.Data;
using API.Data.Encryption.DTOs;
using API.Filters;
using API.Services.Encryption;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace API.Tests;

[CollectionDefinition(nameof(SensitiveLoggingTests), DisableParallelization = true)]
public class SensitiveLoggingCollection;

[Collection(nameof(SensitiveLoggingTests))]
public sealed class SensitiveLoggingTests : IDisposable
{
    private const string PatientName = "Erika Musterfrau";

    public void Dispose() => SensitiveLogging.Configure(null);

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("yes", false)]
    [InlineData("false", false)]
    [InlineData("true", true)]
    public void IsOffUnlessSetToTrue(string? value, bool expected)
    {
        SensitiveLogging.Configure(value);
        Assert.Equal(expected, SensitiveLogging.Enabled);
    }

    [Theory]
    [InlineData("false")]
    [InlineData("true")]
    public async Task InvalidModel_LogsValuesOnlyWhenEnabled(string setting)
    {
        SensitiveLogging.Configure(setting);
        var logger = new ListLogger<ModelStateLoggingFilter>();
        var actionContext = new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor());
        actionContext.ModelState.AddModelError("patient.name", $"The value '{PatientName}' is not valid.");
        var context = new ActionExecutingContext(actionContext, [], new Dictionary<string, object?>(), new object());

        await new ModelStateLoggingFilter(logger).OnActionExecutionAsync(context,
            () => throw new InvalidOperationException("must not run"));

        Assert.IsType<BadRequestObjectResult>(context.Result);
        Assert.Contains(logger.Messages, m => m.Contains("patient.name", StringComparison.Ordinal));
        Assert.Equal(setting == "true", logger.Messages.Any(m => m.Contains(PatientName, StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("false")]
    [InlineData("true")]
    public async Task EncryptedRequest_LogsContentOnlyWhenEnabled(string setting)
    {
        SensitiveLogging.Configure(setting);
        var logger = new ListLogger<EncryptedRequestFilter>();
        var encryption = Substitute.For<IEncryptionService>();
        encryption.DecryptAsync(default!, default, default).ReturnsForAnyArgs($"{{\"name\":\"{PatientName}\"}}");
        encryption.EncryptAsync(default, default, default!, default).ReturnsForAnyArgs(
            new EncryptedResponse { Success = true, Payload = "encrypted", MessageType = 1, ServerDeviceId = 1 });
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var user = new UserEntity { Id = Guid.NewGuid(), FirstName = "Test", LastName = "User", Name = "Test User", AuthProvider = "keycloak", AuthProviderUserId = "test-user" };
        db.UserEntities.Add(user);
        await db.SaveChangesAsync();
        var filter = new EncryptedRequestFilter(encryption, logger, db, required: true);

        var http = new DefaultHttpContext();
        http.Request.Method = "POST";
        http.Request.ContentType = "application/x-e2ee+json";
        http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(
            $"{{\"senderId\":\"{user.Id}\",\"senderDeviceId\":1,\"recipientId\":\"{user.Id}\"," +
            "\"recipientDeviceId\":1,\"messageType\":1,\"ciphertext\":\"AAAA\"}"));
        http.Response.Body = new MemoryStream();
        var actionContext = new ActionContext(http, new RouteData(), new ActionDescriptor());

        var ran = false;
        var request = new ResourceExecutingContext(actionContext, [], []);
        await filter.OnResourceExecutionAsync(request, () =>
        {
            ran = true;
            return Task.FromResult(new ResourceExecutedContext(actionContext, []));
        });
        Assert.True(ran, (request.Result as ObjectResult)?.Value?.ToString());

        var result = new ResultExecutingContext(actionContext, [], new OkResult(), new object());
        await filter.OnResultExecutionAsync(result, async () =>
        {
            http.Response.ContentType = "application/json";
            await http.Response.WriteAsync($"{{\"answer\":\"{PatientName}\"}}");
            return new ResultExecutedContext(actionContext, [], result.Result, new object());
        });

        Assert.Equal((int)HttpStatusCode.OK, http.Response.StatusCode);
        Assert.Equal(setting == "true" ? 2 : 0,
            logger.Messages.Count(m => m.Contains(PatientName, StringComparison.Ordinal)));
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception) + exception);
    }
}
