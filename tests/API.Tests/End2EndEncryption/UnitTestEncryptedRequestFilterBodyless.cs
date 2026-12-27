using API;
using API.Filters;
using API.Services.Encryption;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace API.Tests.End2EndEncryption;

// Without the headers, GET and DELETE must never return plain text if encryption is required.
public class UnitTestEncryptedRequestFilterBodyless
{
    private static IEncryptionService EncryptionWithKeys(bool hasKeys)
    {
        var service = Substitute.For<IEncryptionService>();
        service.CanEncryptAsync(default, default, default, default).ReturnsForAnyArgs(hasKeys);
        return service;
    }

    private static EncryptedRequestFilter CreateFilter(bool required, bool hasKeys) => new(
        EncryptionWithKeys(hasKeys),
        NullLogger<EncryptedRequestFilter>.Instance,
        new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options),
        required);

    private static async Task<(ResourceExecutingContext Context, bool NextCalled)> Run(
        bool required, string method, Dictionary<string, string>? headers = null, bool hasKeys = true)
    {
        var http = new DefaultHttpContext();
        http.Request.Method = method;
        foreach (var (key, value) in headers ?? new())
        {
            http.Request.Headers[key] = value;
        }

        var context = new ResourceExecutingContext(
            new ActionContext(http, new RouteData(), new ActionDescriptor()),
            new List<IFilterMetadata>(), new List<IValueProviderFactory>());

        var nextCalled = false;
        await CreateFilter(required, hasKeys).OnResourceExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult(new ResourceExecutedContext(context, new List<IFilterMetadata>()));
        });
        return (context, nextCalled);
    }

    private static Dictionary<string, string> E2eeHeaders() => new()
    {
        ["X-E2EE-Request"] = "1",
        ["X-E2EE-Recipient-Id"] = Guid.NewGuid().ToString(),
        ["X-E2EE-Recipient-DeviceId"] = "1"
    };

    [Theory]
    [InlineData("GET")]
    [InlineData("DELETE")]
    public async Task Required_WithoutHeaders_IsRejected(string method)
    {
        var (context, nextCalled) = await Run(required: true, method);

        Assert.False(nextCalled);
        Assert.IsType<BadRequestObjectResult>(context.Result);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("DELETE")]
    public async Task Required_WithHeaders_PassesAndEncryptsResponse(string method)
    {
        var (context, nextCalled) = await Run(required: true, method, E2eeHeaders());

        Assert.True(nextCalled);
        Assert.True(EncryptedRequestFilter.WillEncryptResponse(context.HttpContext));
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("DELETE")]
    public async Task WithoutDeviceKeys_NothingIsExecutedAndTheClientIsAskedToRenewThem(string method)
    {
        var (context, nextCalled) = await Run(required: true, method, E2eeHeaders(), hasKeys: false);

        Assert.False(nextCalled);
        Assert.IsType<BadRequestObjectResult>(context.Result);
        Assert.Equal("true", context.HttpContext.Response.Headers["X-E2EE-Reset"]);
    }

    [Fact]
    public async Task Optional_WithoutHeaders_PassesUnencrypted()
    {
        var (context, nextCalled) = await Run(required: false, "GET");

        Assert.True(nextCalled);
        Assert.False(EncryptedRequestFilter.WillEncryptResponse(context.HttpContext));
    }

    [Fact]
    public async Task Required_Options_IsNotRejected()
    {
        var (_, nextCalled) = await Run(required: true, "OPTIONS");
        Assert.True(nextCalled);
    }
}
