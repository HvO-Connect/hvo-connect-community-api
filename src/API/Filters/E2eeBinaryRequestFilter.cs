using API.Data.Encryption.DTOs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace API.Filters;

// Reads binary E2EE requests before the JSON parser sees them and stores them in HttpContext.Items.
// Binary data that is marked as JSON is rejected with 415. Everything else passes unchanged.
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class E2eeBinaryRequestAttribute : Attribute, IFilterFactory
{
    public bool IsReusable => false;

    public IFilterMetadata CreateInstance(IServiceProvider serviceProvider) =>
        new E2eeBinaryRequestFilter(
            serviceProvider.GetRequiredService<ILogger<E2eeBinaryRequestFilter>>());
}

public sealed class E2eeBinaryRequestFilter : IAsyncResourceFilter
{
    public const string BinaryContentType = "application/x-e2ee-binary";
    public const string HeaderMessageType = "X-E2EE-MessageType";
    public const string HeaderSenderId = "X-E2EE-SenderId";
    public const string HeaderSenderDeviceId = "X-E2EE-SenderDeviceId";
    public const string HeaderRecipientId = "X-E2EE-RecipientId";
    public const string HeaderRecipientDeviceId = "X-E2EE-RecipientDeviceId";

    // Key in HttpContext.Items
    public const string BinaryEnvelopeKey = "E2EE_BinaryEnvelope";

    private const int JsonProbeBytes = 16;
    private readonly ILogger<E2eeBinaryRequestFilter> _logger;

    public E2eeBinaryRequestFilter(ILogger<E2eeBinaryRequestFilter> logger)
    {
        _logger = logger;
    }

    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        var ct = request.ContentType ?? string.Empty;
        var path = request.Path;
        var method = request.Method;

        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) ||
            HttpMethods.IsDelete(method) || HttpMethods.IsOptions(method))
        {
            await next();
            return;
        }

        var isBinaryCt = ct.StartsWith(BinaryContentType, StringComparison.OrdinalIgnoreCase);
        var hasE2EeHeader = request.Headers.ContainsKey(HeaderMessageType);

        if (isBinaryCt || hasE2EeHeader)
        {
            _logger.LogInformation(
                "Binary E2EE request detected for {Method} {Path} (ContentType={Ct}, HasE2EEHeader={H})",
                method, path, ct, hasE2EeHeader);

            request.EnableBuffering();
            if (request.Body.CanSeek) request.Body.Position = 0;

            using var ms = new MemoryStream();
            await request.Body.CopyToAsync(ms, context.HttpContext.RequestAborted);
            var rawBytes = ms.ToArray();

            if (rawBytes.Length == 0)
            {
                _logger.LogWarning("Binary E2EE body is empty for {Method} {Path}.", method, path);
                context.Result = new BadRequestObjectResult(new
                {
                    Error = "Empty binary E2EE body",
                    Details = "The request body must contain the raw PreKey ciphertext bytes."
                });
                return;
            }

            var envelope = TryBuildEnvelope(rawBytes, request.Headers, path, method);
            if (envelope is null)
            {
                context.Result = new BadRequestObjectResult(new
                {
                    Error = "Missing or invalid E2EE headers",
                    Details = $"Binary E2EE requests require: {HeaderMessageType}, {HeaderSenderId}, " +
                              $"{HeaderSenderDeviceId}, {HeaderRecipientId}, {HeaderRecipientDeviceId}."
                });
                return;
            }

            context.HttpContext.Items[BinaryEnvelopeKey] = envelope;

            _logger.LogInformation(
                "Binary E2EE envelope accepted: MessageType={Mt}, Sender={Sid}:{Sdid} → Recipient={Rid}:{Rdid}, Bytes={B}",
                envelope.MessageType, envelope.SenderId, envelope.SenderDeviceId,
                envelope.RecipientId, envelope.RecipientDeviceId, rawBytes.Length);

            await next();
            return;
        }

        if (ct.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) &&
            request.ContentLength is > 0)
        {
            request.EnableBuffering();
            if (request.Body.CanSeek) request.Body.Position = 0;

            var probe = new byte[JsonProbeBytes];
            var read = await request.Body.ReadAsync(probe.AsMemory(0, JsonProbeBytes),
                context.HttpContext.RequestAborted);

            if (request.Body.CanSeek) request.Body.Position = 0;

            if (read > 0 && LooksBinary(probe, read))
            {
                var hex = Convert.ToHexString(probe, 0, read);
                _logger.LogWarning(
                    "Content-Type is application/json but body is binary for {Method} {Path}. " +
                    "Use Content-Type: {BinCt} with E2EE headers.",
                    method, path, BinaryContentType);

                context.Result = new ObjectResult(new
                {
                    Error = "Binary body with JSON Content-Type",
                    Details = $"Body appears to be binary data but Content-Type is application/json. " +
                              $"For binary E2EE PreKey payloads use Content-Type: {BinaryContentType} and " +
                              $"include headers: {HeaderMessageType}, {HeaderSenderId}, {HeaderSenderDeviceId}, " +
                              $"{HeaderRecipientId}, {HeaderRecipientDeviceId}.",
                    BodyPreviewHex = hex
                })
                { StatusCode = StatusCodes.Status415UnsupportedMediaType };
                return;
            }
        }

        await next();
    }

    private BinaryPreKeyEnvelope? TryBuildEnvelope(
        byte[] rawBytes, IHeaderDictionary headers, PathString path, string method)
    {
        if (!headers.TryGetValue(HeaderMessageType, out var mtVals) ||
            !int.TryParse(mtVals.FirstOrDefault(), out var messageType))
        {
            _logger.LogWarning("Missing/invalid header {H} for binary E2EE {Method} {Path}.", HeaderMessageType, method, path);
            return null;
        }

        if (!headers.TryGetValue(HeaderSenderId, out var senderIdVals) ||
            !Guid.TryParse(senderIdVals.FirstOrDefault(), out var senderId))
        {
            _logger.LogWarning("Missing/invalid header {H} for binary E2EE {Method} {Path}.", HeaderSenderId, method, path);
            return null;
        }

        if (!headers.TryGetValue(HeaderSenderDeviceId, out var senderDevVals) ||
            !int.TryParse(senderDevVals.FirstOrDefault(), out var senderDeviceId))
        {
            _logger.LogWarning("Missing/invalid header {H} for binary E2EE {Method} {Path}.", HeaderSenderDeviceId, method, path);
            return null;
        }

        if (!headers.TryGetValue(HeaderRecipientId, out var recipIdVals) ||
            !Guid.TryParse(recipIdVals.FirstOrDefault(), out var recipientId))
        {
            _logger.LogWarning("Missing/invalid header {H} for binary E2EE {Method} {Path}.", HeaderRecipientId, method, path);
            return null;
        }

        if (!headers.TryGetValue(HeaderRecipientDeviceId, out var recipDevVals) ||
            !int.TryParse(recipDevVals.FirstOrDefault(), out var recipientDeviceId))
        {
            _logger.LogWarning("Missing/invalid header {H} for binary E2EE {Method} {Path}.", HeaderRecipientDeviceId, method, path);
            return null;
        }

        return new BinaryPreKeyEnvelope
        {
            RawBytes = rawBytes,
            MessageType = messageType,
            SenderId = senderId,
            SenderDeviceId = senderDeviceId,
            RecipientId = recipientId,
            RecipientDeviceId = recipientDeviceId
        };
    }

    // True if the first character can't be the start of a JSON value.
    public static bool LooksBinary(byte[] probe, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var b = probe[i];
            if (b is 0x20 or 0x09 or 0x0D or 0x0A) continue;

            return b is not (
                (byte)'{' or (byte)'[' or (byte)'"' or (byte)'-' or
                (byte)'0' or (byte)'1' or (byte)'2' or (byte)'3' or (byte)'4' or
                (byte)'5' or (byte)'6' or (byte)'7' or (byte)'8' or (byte)'9' or
                (byte)'t' or (byte)'f' or (byte)'n');
        }
        return false; // Only spaces, the JSON parser decides
    }
}

public static class E2eeBinaryRequestExtensions
{
    public static BinaryPreKeyEnvelope? GetBinaryPreKeyEnvelope(this HttpContext context) =>
        context.Items.TryGetValue(E2eeBinaryRequestFilter.BinaryEnvelopeKey, out var env)
            ? env as BinaryPreKeyEnvelope
            : null;
}

