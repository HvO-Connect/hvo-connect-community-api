using System.Text;
using API.Data.Encryption.DTOs;
using API.Filters;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace API.Tests.End2EndEncryption;

// JSON passes unchanged.
// Binary requests with the right headers are stored in Items.
// Binary data that is marked as JSON returns 415.
public class E2eeBinaryRequestFilterTests
{
    private static readonly Guid SenderId = Guid.NewGuid();
    private static readonly Guid RecipientId = Guid.NewGuid();
    private const int SenderDeviceId = 1;
    private const int RecipientDeviceId = 2;
    private const int MessageType = 3;

    // Starts like a real Signal message
    private static readonly byte[] FakeBinaryBlob = new byte[]
    {
        0x08, 0x03, 0x12, 0x20, 0xAB, 0xCD, 0xEF, 0x01,
        0x23, 0x45, 0x67, 0x89, 0xAB, 0xCD, 0xEF, 0x01
    };

    private static readonly byte[] JsonPayload = Encoding.UTF8.GetBytes("{\"hello\":\"world\"}");

    private static E2eeBinaryRequestFilter CreateFilter() =>
        new(NullLogger<E2eeBinaryRequestFilter>.Instance);

    private static (ResourceExecutingContext context, bool nextCalled) BuildContext(
        string method,
        string contentType,
        byte[] body,
        long? contentLength = null,
        Dictionary<string, string>? extraHeaders = null)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = method;
        httpContext.Request.ContentType = contentType;
        httpContext.Request.ContentLength = contentLength ?? body.Length;
        httpContext.Request.Body = new MemoryStream(body);

        if (extraHeaders != null)
        {
            foreach (var (key, value) in extraHeaders)
                httpContext.Request.Headers[key] = value;
        }

        var actionContext = new ActionContext(
            httpContext,
            new RouteData(),
            new ActionDescriptor());

        var context = new ResourceExecutingContext(
            actionContext,
            filters: new List<IFilterMetadata>(),
            valueProviderFactories: new List<Microsoft.AspNetCore.Mvc.ModelBinding.IValueProviderFactory>());

        return (context, false);
    }

    private static Dictionary<string, string> ValidE2EeHeaders() => new()
    {
        [E2eeBinaryRequestFilter.HeaderMessageType] = MessageType.ToString(),
        [E2eeBinaryRequestFilter.HeaderSenderId] = SenderId.ToString(),
        [E2eeBinaryRequestFilter.HeaderSenderDeviceId] = SenderDeviceId.ToString(),
        [E2eeBinaryRequestFilter.HeaderRecipientId] = RecipientId.ToString(),
        [E2eeBinaryRequestFilter.HeaderRecipientDeviceId] = RecipientDeviceId.ToString()
    };

    private static async Task<(IActionResult? result, bool nextCalled, ResourceExecutingContext ctx)>
        RunFilter(
            string method,
            string contentType,
            byte[] body,
            long? contentLength = null,
            Dictionary<string, string>? extraHeaders = null)
    {
        var filter = CreateFilter();
        var (context, _) = BuildContext(method, contentType, body, contentLength, extraHeaders);

        var nextCalled = false;
        ResourceExecutionDelegate next = () =>
        {
            nextCalled = true;
            return Task.FromResult<ResourceExecutedContext>(null!);
        };

        await filter.OnResourceExecutionAsync(context, next);
        return (context.Result, nextCalled, context);
    }

    [Fact]
    public async Task NormalJsonFlow_PostWithJsonBody_PassesThrough()
    {
        var (result, nextCalled, ctx) = await RunFilter(
            method: "POST",
            contentType: "application/json",
            body: JsonPayload);

        Assert.True(nextCalled, "next() must be called for valid JSON requests");
        Assert.Null(result);
        Assert.False(ctx.HttpContext.Items.ContainsKey(E2eeBinaryRequestFilter.BinaryEnvelopeKey));
    }

    [Fact]
    public async Task NormalJsonFlow_PutWithJsonBody_PassesThrough()
    {
        var (result, nextCalled, _) = await RunFilter(
            method: "PUT",
            contentType: "application/json",
            body: JsonPayload);

        Assert.True(nextCalled);
        Assert.Null(result);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    [InlineData("DELETE")]
    [InlineData("OPTIONS")]
    public async Task BodyLessMethods_AlwaysPassThrough(string method)
    {
        var (result, nextCalled, _) = await RunFilter(
            method: method,
            contentType: "application/json",
            body: FakeBinaryBlob); // Ignored, because GET has no body

        Assert.True(nextCalled);
        Assert.Null(result);
    }

    [Fact]
    public async Task BinaryFlow_BinaryContentType_EnvelopeStoredInItems()
    {
        var (result, nextCalled, ctx) = await RunFilter(
            method: "POST",
            contentType: E2eeBinaryRequestFilter.BinaryContentType,
            body: FakeBinaryBlob,
            extraHeaders: ValidE2EeHeaders());

        Assert.True(nextCalled, "next() must be called after successful binary parse");
        Assert.Null(result);

        var envelope = ctx.HttpContext.GetBinaryPreKeyEnvelope();
        Assert.NotNull(envelope);
        Assert.Equal(FakeBinaryBlob, envelope!.RawBytes);
        Assert.Equal(MessageType, envelope.MessageType);
        Assert.Equal(SenderId, envelope.SenderId);
        Assert.Equal(SenderDeviceId, envelope.SenderDeviceId);
        Assert.Equal(RecipientId, envelope.RecipientId);
        Assert.Equal(RecipientDeviceId, envelope.RecipientDeviceId);
    }

    [Fact]
    public async Task BinaryFlow_E2EeMessageTypeHeaderOnly_EnvelopeStored()
    {
        // The header alone is enough
        var (result, nextCalled, ctx) = await RunFilter(
            method: "POST",
            contentType: "application/octet-stream",
            body: FakeBinaryBlob,
            extraHeaders: ValidE2EeHeaders());

        Assert.True(nextCalled);
        Assert.Null(result);
        Assert.NotNull(ctx.HttpContext.GetBinaryPreKeyEnvelope());
    }

    [Fact]
    public async Task BinaryFlow_EmptyBody_Returns400()
    {
        var (result, nextCalled, _) = await RunFilter(
            method: "POST",
            contentType: E2eeBinaryRequestFilter.BinaryContentType,
            body: Array.Empty<byte>(),
            extraHeaders: ValidE2EeHeaders());

        Assert.False(nextCalled);
        var bad = Assert.IsType<BadRequestObjectResult>(result);
        var json = System.Text.Json.JsonSerializer.Serialize(bad.Value);
        Assert.Contains("Empty binary E2EE body", json);
    }

    [Fact]
    public async Task BinaryFlow_MissingMessageTypeHeader_Returns400()
    {
        var headers = ValidE2EeHeaders();
        headers.Remove(E2eeBinaryRequestFilter.HeaderMessageType);

        // The content type alone is not enough, the headers are missing
        var (result, nextCalled, _) = await RunFilter(
            method: "POST",
            contentType: E2eeBinaryRequestFilter.BinaryContentType,
            body: FakeBinaryBlob,
            extraHeaders: headers);

        Assert.False(nextCalled);
        var bad = Assert.IsType<BadRequestObjectResult>(result);
        var json = System.Text.Json.JsonSerializer.Serialize(bad.Value);
        Assert.Contains("Missing or invalid E2EE headers", json);
    }

    [Theory]
    [InlineData(nameof(E2eeBinaryRequestFilter.HeaderSenderId))]
    [InlineData(nameof(E2eeBinaryRequestFilter.HeaderSenderDeviceId))]
    [InlineData(nameof(E2eeBinaryRequestFilter.HeaderRecipientId))]
    [InlineData(nameof(E2eeBinaryRequestFilter.HeaderRecipientDeviceId))]
    public async Task BinaryFlow_MissingIndividualHeader_Returns400(string headerConstName)
    {
        var headerValue = (string)typeof(E2eeBinaryRequestFilter)
            .GetField(headerConstName)!.GetValue(null)!;

        var headers = ValidE2EeHeaders();
        headers.Remove(headerValue);

        var (result, nextCalled, _) = await RunFilter(
            method: "POST",
            contentType: E2eeBinaryRequestFilter.BinaryContentType,
            body: FakeBinaryBlob,
            extraHeaders: headers);

        Assert.False(nextCalled);
        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task MismatchFlow_JsonContentType_BinaryBody_Returns415()
    {
        var (result, nextCalled, _) = await RunFilter(
            method: "POST",
            contentType: "application/json",
            body: FakeBinaryBlob,
            contentLength: FakeBinaryBlob.Length); // Without a length, the content is not checked

        Assert.False(nextCalled, "next() must NOT be called on mismatch");
        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status415UnsupportedMediaType, objectResult.StatusCode);

        var json = System.Text.Json.JsonSerializer.Serialize(objectResult.Value);
        Assert.Contains("Binary body with JSON Content-Type", json);
        Assert.Contains(E2eeBinaryRequestFilter.BinaryContentType, json);
        Assert.Contains("0803", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MismatchFlow_Response_ContainsHexPreview()
    {
        var (result, _, _) = await RunFilter(
            method: "POST",
            contentType: "application/json",
            body: FakeBinaryBlob,
            contentLength: FakeBinaryBlob.Length);

        var objectResult = Assert.IsType<ObjectResult>(result);
        var json = System.Text.Json.JsonSerializer.Serialize(objectResult.Value);
        Assert.Contains("BodyPreviewHex", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MismatchFlow_JsonContentType_ValidJsonBody_PassesThrough()
    {
        var (result, nextCalled, _) = await RunFilter(
            method: "POST",
            contentType: "application/json",
            body: Encoding.UTF8.GetBytes("{\"key\":\"value\"}"),
            contentLength: 15);

        Assert.True(nextCalled);
        Assert.Null(result);
    }

    [Theory]
    [InlineData(new byte[] { 0x08, 0x03 }, true)]      // Protobuf
    [InlineData(new byte[] { 0xFF, 0x00 }, true)]
    [InlineData(new byte[] { 0x00, 0x01 }, true)]
    [InlineData(new byte[] { (byte)'{' }, false)]      // Object
    [InlineData(new byte[] { (byte)'[' }, false)]      // Array
    [InlineData(new byte[] { (byte)'"' }, false)]      // String
    [InlineData(new byte[] { (byte)'-' }, false)]      // Negative number
    [InlineData(new byte[] { (byte)'1' }, false)]      // Number
    [InlineData(new byte[] { (byte)'t' }, false)]      // true
    [InlineData(new byte[] { (byte)'f' }, false)]      // false
    [InlineData(new byte[] { (byte)'n' }, false)]      // null
    [InlineData(new byte[] { 0x20, 0x09, (byte)'{' }, false)] // Spaces before JSON
    [InlineData(new byte[] { 0x20, 0x09, 0x08 }, true)]       // Spaces before binary data
    public void LooksBinary_Heuristic_ReturnsExpected(byte[] probe, bool expected)
    {
        var result = E2eeBinaryRequestFilter.LooksBinary(probe, probe.Length);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void LooksBinary_AllWhitespace_ReturnsFalse()
    {
        var ws = new byte[] { 0x20, 0x20, 0x09, 0x0D, 0x0A };
        Assert.False(E2eeBinaryRequestFilter.LooksBinary(ws, ws.Length));
    }

    [Fact]
    public void GetBinaryPreKeyEnvelope_WhenNotSet_ReturnsNull()
    {
        var httpContext = new DefaultHttpContext();
        Assert.Null(httpContext.GetBinaryPreKeyEnvelope());
    }

    [Fact]
    public void GetBinaryPreKeyEnvelope_WhenSet_ReturnsEnvelope()
    {
        var httpContext = new DefaultHttpContext();
        var expected = new BinaryPreKeyEnvelope
        {
            RawBytes = new byte[] { 0x01, 0x02 },
            MessageType = 3,
            SenderId = Guid.NewGuid(),
            SenderDeviceId = 1,
            RecipientId = Guid.NewGuid(),
            RecipientDeviceId = 2
        };

        httpContext.Items[E2eeBinaryRequestFilter.BinaryEnvelopeKey] = expected;
        var actual = httpContext.GetBinaryPreKeyEnvelope();

        Assert.Same(expected, actual);
    }
}

