using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using API.Data;
using API.Data.Encryption.DTOs;
using API.Services.Encryption;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace API.Filters;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class EncryptedRequestAttribute : Attribute, IFilterFactory
{
    public bool Required { get; set; } = true;

    public bool IsReusable => false;

    public IFilterMetadata CreateInstance(IServiceProvider serviceProvider)
    {
        return new EncryptedRequestFilter(
            serviceProvider.GetRequiredService<IEncryptionService>(),
            serviceProvider.GetRequiredService<ILogger<EncryptedRequestFilter>>(),
            serviceProvider.GetRequiredService<ApplicationDbContext>(),
            Required);
    }
}

public class EncryptedRequestFilter : IAsyncResourceFilter, IAsyncResultFilter
{
    private readonly IEncryptionService _encryptionService;
    private readonly ILogger<EncryptedRequestFilter> _logger;
    private readonly ApplicationDbContext _dbContext;
    private readonly bool _required;
    private const string DecryptedBodyKey = "DecryptedBody";
    private const string SenderInfoKey = "E2EE_SenderInfo";

    // True if the response gets encrypted. For endpoints that must never answer in plain text.
    public static bool WillEncryptResponse(HttpContext httpContext) => httpContext.Items.ContainsKey(SenderInfoKey);

    public EncryptedRequestFilter(IEncryptionService encryptionService, ILogger<EncryptedRequestFilter> logger, ApplicationDbContext dbContext, bool required)
    {
        _encryptionService = encryptionService;
        _logger = logger;
        _dbContext = dbContext;
        _required = required;
    }

    // The app names the server as recipient, so the device is looked up by the logged-in user.
    private Guid? GetDeviceOwnerId(HttpContext httpContext)
    {
        var userId = httpContext.GetLoggedInUserId(_dbContext);
        return userId == Guid.Empty ? null : userId;
    }

    private void LogSensitiveBody(string? body, string method, PathString endpoint)
    {
        if (SensitiveLogging.Enabled)
        {
            _logger.LogDebug("Request body for {Method} {Endpoint}: {Body}", method, endpoint, body);
        }
    }

    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var endpoint = context.HttpContext.Request.Path;
        var method = context.HttpContext.Request.Method;
        _logger.LogInformation("Processing request: {Method} {Endpoint}", method, endpoint);

        // Some clients also send a body with DELETE, so the method alone does not decide.
        var methodsUsuallyWithoutBody = new[] { "GET", "HEAD", "OPTIONS", "DELETE" };
        var contentLength = context.HttpContext.Request.ContentLength ?? 0;

        if (methodsUsuallyWithoutBody.Contains(method, StringComparer.OrdinalIgnoreCase) && contentLength == 0)
        {
            var req = context.HttpContext.Request;

            if (req.Headers.TryGetValue("X-E2EE-Request", out var reqFlag) && reqFlag.Count > 0 && reqFlag.ToString() == "1")
            {
                // Without a body, these headers ask for an encrypted response:
                // X-E2EE-Request: 1, X-E2EE-Recipient-Id: <guid>, X-E2EE-Recipient-DeviceId: <int>
                if (req.Headers.TryGetValue("X-E2EE-Recipient-Id", out var recipIdHeader) && req.Headers.TryGetValue("X-E2EE-Recipient-DeviceId", out var recipDeviceHeader))
                {
                    if (Guid.TryParse(recipIdHeader.ToString(), out var recipGuid) && int.TryParse(recipDeviceHeader.ToString(), out var recipDeviceId))
                    {
                        if (!await _encryptionService.CanEncryptAsync(recipGuid, recipDeviceId, GetDeviceOwnerId(context.HttpContext), context.HttpContext.RequestAborted))
                        {
                            _logger.LogWarning("No keys for device {DeviceId} at {Method} {Endpoint}. The client has to register its keys again.", recipDeviceId, method, endpoint);
                            context.HttpContext.Response.Headers["X-E2EE-Reset"] = "true";
                            context.Result = new BadRequestObjectResult(new { Error = "Encryption keys missing" });
                            return;
                        }

                        context.HttpContext.Items[SenderInfoKey] = (recipGuid, recipDeviceId);
                        _logger.LogDebug("Response for {Method} {Endpoint} will be encrypted for device {DeviceId}.", method, endpoint, recipDeviceId);
                        await next();
                        return;
                    }

                    _logger.LogWarning("The E2EE recipient headers for {Method} {Endpoint} could not be parsed.", method, endpoint);
                }
                else
                {
                    _logger.LogWarning("The E2EE recipient headers for {Method} {Endpoint} are missing.", method, endpoint);
                }

                context.Result = new BadRequestObjectResult(new { Error = "Invalid E2EE header values. Expected X-E2EE-Recipient-Id and X-E2EE-Recipient-DeviceId." });
                return;
            }

            // Without the headers the response would be plain text, which is not allowed if encryption is required.
            if (_required && !HttpMethods.IsOptions(method))
            {
                _logger.LogWarning("Unencrypted bodyless request rejected for {Method} {Endpoint}: X-E2EE-Request header missing.", method, endpoint);
                context.Result = new BadRequestObjectResult(new { Error = "Encrypted request required" });
                return;
            }

            _logger.LogDebug("No X-E2EE-Request header for {Method} {Endpoint}, the response is not encrypted.", method, endpoint);
            await next();
            return;
        }

        var contentType = context.HttpContext.Request.ContentType;
        var isEncryptedRequest = contentType?.Contains("application/x-e2ee+json", StringComparison.OrdinalIgnoreCase) == true;

        if (!isEncryptedRequest)
        {
            if (_required)
            {
                _logger.LogWarning("Unencrypted request rejected for {Method} {Endpoint}. Content-Type: {ContentType}", method, endpoint, contentType);
                context.Result = new BadRequestObjectResult(new { Error = "Encrypted request required" });
                return;
            }

            _logger.LogDebug("Passthrough unencrypted request (Not required) for {Method} {Endpoint}.", method, endpoint);
            await next();
            return;
        }

        string? body = null;

        try
        {
            var cancellationToken = context.HttpContext.RequestAborted;

            _logger.LogDebug("ContentType: {ContentType}, ContentLength: {ContentLength}, CanSeek before buffering: {CanSeek}",
                contentType,
                context.HttpContext.Request.ContentLength,
                context.HttpContext.Request.Body.CanSeek);

            context.HttpContext.Request.EnableBuffering();

            // Buffering may already have read the stream.
            if (context.HttpContext.Request.Body.CanSeek)
            {
                context.HttpContext.Request.Body.Position = 0;
                _logger.LogDebug("Body position set to 0 after EnableBuffering");
            }
            else
            {
                _logger.LogWarning("Body is not seekable after EnableBuffering - this may cause reading issues");
            }

            using (var reader = new StreamReader(context.HttpContext.Request.Body, Encoding.UTF8, leaveOpen: true))
            {
                body = await reader.ReadToEndAsync();
            }

            _logger.LogDebug("Read body length: {BodyLength}", body?.Length ?? 0);
            LogSensitiveBody(body, method, endpoint);

            if (context.HttpContext.Request.Body.CanSeek)
            {
                context.HttpContext.Request.Body.Position = 0;
            }

            if (string.IsNullOrWhiteSpace(body))
            {
                _logger.LogWarning("Encrypted request body is empty for {Method} {Endpoint}. ContentLength header: {ContentLength}",
                    method, endpoint, context.HttpContext.Request.ContentLength);
                context.Result = new BadRequestObjectResult(new { Error = "Empty request body" });
                return;
            }

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            static bool HasAnyProperty(JsonElement element, params string[] names)
            {
                // Also searches in arrays and in JSON that was encoded twice.
                switch (element.ValueKind)
                {
                    case JsonValueKind.Object:
                        foreach (var name in names)
                        {
                            if (element.TryGetProperty(name, out _))
                            {
                                return true;
                            }
                        }
                        return false;

                    case JsonValueKind.Array:
                        foreach (var item in element.EnumerateArray())
                        {
                            if (HasAnyProperty(item, names))
                                return true;
                        }
                        return false;

                    case JsonValueKind.String:
                        var s = element.GetString();
                        if (string.IsNullOrWhiteSpace(s)) return false;
                        try
                        {
                            using var innerDoc = JsonDocument.Parse(s);
                            return HasAnyProperty(innerDoc.RootElement, names);
                        }
                        catch (JsonException)
                        {
                            return false;
                        }

                    default:
                        return false;
                }
            }

            var hasSenderId = HasAnyProperty(root, "SenderId", "senderId");
            var hasSenderDeviceId = HasAnyProperty(root, "SenderDeviceId", "senderDeviceId");
            var hasRecipientId = HasAnyProperty(root, "RecipientId", "recipientId");
            var hasRecipientDeviceId = HasAnyProperty(root, "RecipientDeviceId", "recipientDeviceId");

            if (!hasSenderId || !hasSenderDeviceId || !hasRecipientId || !hasRecipientDeviceId)
            {
                var missing = new List<string>();
                if (!hasSenderId) missing.Add("SenderId/senderId");
                if (!hasSenderDeviceId) missing.Add("SenderDeviceId/senderDeviceId");
                if (!hasRecipientId) missing.Add("RecipientId/recipientId");
                if (!hasRecipientDeviceId) missing.Add("RecipientDeviceId/recipientDeviceId");

                _logger.LogWarning("Encrypted envelope missing required fields for {Method} {Endpoint}. Missing: {Missing}", method, endpoint, string.Join(", ", missing));

                context.Result = new BadRequestObjectResult(new { Error = "Invalid envelope: missing required fields" });
                return;
            }

            JsonElement envelopeElement = root;
            if (envelopeElement.ValueKind == JsonValueKind.String)
            {
                var s = envelopeElement.GetString();
                if (!string.IsNullOrWhiteSpace(s))
                {
                    try
                    {
                        using var inner = JsonDocument.Parse(s);
                        envelopeElement = inner.RootElement.Clone();
                    }
                    catch (JsonException)
                    {
                        _logger.LogWarning("Encrypted envelope is a string but cannot be parsed as JSON for {Method} {Endpoint}.", method, endpoint);
                        context.Result = new BadRequestObjectResult(new { Error = "Invalid envelope format" });
                        return;
                    }
                }
            }

            if (envelopeElement.ValueKind != JsonValueKind.Object)
            {
                _logger.LogWarning("Encrypted envelope is not a JSON object for {Method} {Endpoint}. ValueKind: {ValueKind}", method, endpoint, envelopeElement.ValueKind);
                context.Result = new BadRequestObjectResult(new { Error = "Invalid envelope format" });
                return;
            }

            static bool TryGetPropertyCaseInsensitive(JsonElement element, string name, out JsonElement value)
            {
                if (element.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in element.EnumerateObject())
                    {
                        if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                        {
                            value = prop.Value;
                            return true;
                        }
                    }
                }
                value = default;
                return false;
            }

            static bool TryGetString(JsonElement element, string[] names, out string? value)
            {
                foreach (var name in names)
                {
                    if (TryGetPropertyCaseInsensitive(element, name, out var prop))
                    {
                        switch (prop.ValueKind)
                        {
                            case JsonValueKind.String:
                                value = prop.GetString();
                                return true;
                            case JsonValueKind.Number:
                            case JsonValueKind.True:
                            case JsonValueKind.False:
                                value = prop.GetRawText();
                                return true;
                            default:
                                value = null;
                                return false;
                        }
                    }
                }
                value = null;
                return false;
            }

            static bool TryGetInt(JsonElement element, string[] names, out int value)
            {
                foreach (var name in names)
                {
                    if (TryGetPropertyCaseInsensitive(element, name, out var prop))
                    {
                        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out value))
                            return true;
                        if (prop.ValueKind == JsonValueKind.String && int.TryParse(prop.GetString(), out value))
                            return true;
                    }
                }
                value = default;
                return false;
            }

            static bool TryGetGuid(JsonElement element, string[] names, out Guid value)
            {
                if (TryGetString(element, names, out var s) && !string.IsNullOrWhiteSpace(s))
                {
                    if (Guid.TryParse(s, out value))
                        return true;
                    if (Guid.TryParseExact(s, "N", out value))
                        return true;
                    if (Guid.TryParseExact(s, "D", out value))
                        return true;
                }
                value = default;
                return false;
            }

            static bool TryGetDateTimeOffset(JsonElement element, string[] names, out DateTimeOffset value)
            {
                if (TryGetString(element, names, out var s) && !string.IsNullOrWhiteSpace(s))
                {
                    if (DateTimeOffset.TryParse(s, out value)) return true;
                }
                value = default;
                return false;
            }

            Guid senderId;
            if (!TryGetGuid(envelopeElement, new[] { "SenderId", "senderId" }, out senderId))
            {
                // Helps to find wrong SenderId values.
                void LogEnvelopeDebugInfo(string label)
                {
                    try
                    {
                        if (TryGetPropertyCaseInsensitive(envelopeElement, "SenderId", out var senderProp) || TryGetPropertyCaseInsensitive(envelopeElement, "senderId", out senderProp))
                        {
                            var kind = senderProp.ValueKind;
                            string raw;
                            try
                            {
                                raw = (kind == JsonValueKind.String) ? (senderProp.GetString() ?? senderProp.GetRawText()) : senderProp.GetRawText();
                            }
                            catch
                            {
                                raw = senderProp.GetRawText();
                            }

                            if (raw != null && raw.Length > 1000) raw = raw.Substring(0, 1000) + "...(truncated)";

                            _logger.LogWarning("{Label}: SenderId property present but parsing failed. ValueKind={ValueKind}, RawValue={RawValue} for {Method} {Endpoint}",
                                label, kind, raw, method, endpoint);
                        }
                        else
                        {
                            _logger.LogWarning("{Label}: SenderId property not found when parsing failed for {Method} {Endpoint}. Envelope ValueKind={ValueKind}", label, method, endpoint, envelopeElement.ValueKind);
                        }

                        if (envelopeElement.ValueKind == JsonValueKind.Object)
                        {
                            var props = new StringBuilder();
                            var first = true;
                            foreach (var p in envelopeElement.EnumerateObject())
                            {
                                if (!first) props.Append(", ");
                                first = false;
                                props.AppendFormat("{0}:{1}", p.Name, p.Value.ValueKind);
                                if (props.Length > 1000) { props.Append("...(truncated)"); break; }
                            }
                            _logger.LogDebug("{Label}: Envelope properties: {Props} for {Method} {Endpoint}", label, props.ToString(), method, endpoint);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "{Label}: Failed to produce envelope debug info for {Method} {Endpoint}", label, method, endpoint);
                    }
                }

                LogEnvelopeDebugInfo("SenderIdParsingFailure");

                var configuration = context.HttpContext.RequestServices?.GetRequiredService<IConfiguration>() ?? new ConfigurationBuilder().Build();
                var provider = configuration["AuthProviderId"]?.Trim().ToLowerInvariant();
                if (TryGetString(envelopeElement, new[] { "SenderId", "senderId" }, out var providerUserId) && !string.IsNullOrWhiteSpace(providerUserId))
                {
                    var mappedUser = string.IsNullOrWhiteSpace(provider)
                        ? null
                        : await _dbContext.UserEntities
                            .AsNoTracking()
                            .FirstOrDefaultAsync(x => x.AuthProvider == provider && x.AuthProviderUserId == providerUserId,
                                cancellationToken: context.HttpContext.RequestAborted);
                    if (mappedUser != null)
                    {
                        senderId = mappedUser.Id;
                        _logger.LogDebug("SenderId mapped via AuthProviderUserId: provider={Provider}, providerUserId={Id} → userId={UserId}", provider, providerUserId, senderId);
                    }
                    else
                    {
                        _logger.LogWarning("SenderId could not be resolved: not a valid GUID and no AuthProviderUserId match. provider={Provider}, value={Value} for {Method} {Endpoint}", provider, providerUserId, method, endpoint);
                        context.Result = new BadRequestObjectResult(new { Error = "Invalid SenderId format" });
                        return;
                    }
                }
                else
                {
                    _logger.LogWarning("Invalid SenderId format in encrypted envelope for {Method} {Endpoint}.", method, endpoint);
                    context.Result = new BadRequestObjectResult(new { Error = "Invalid SenderId format" });
                    return;
                }
            }
            else if (senderId != Guid.Empty)
            {
                // The id can also be the id at the login server, so check whether the user exists.
                var userExists = await _dbContext.UserEntities
                    .AsNoTracking()
                    .AnyAsync(u => u.Id == senderId, cancellationToken: context.HttpContext.RequestAborted);

                if (!userExists)
                {
                    if (TryGetString(envelopeElement, new[] { "SenderId", "senderId" }, out var rawSenderValue) && !string.IsNullOrWhiteSpace(rawSenderValue))
                    {
                        var cfgForMapping = context.HttpContext.RequestServices?.GetRequiredService<IConfiguration>() ?? new ConfigurationBuilder().Build();
                        var providerForMapping = cfgForMapping["AuthProviderId"]?.Trim().ToLowerInvariant();

                        var mappedUser = string.IsNullOrWhiteSpace(providerForMapping)
                            ? null
                            : await _dbContext.UserEntities
                                .AsNoTracking()
                                .FirstOrDefaultAsync(u => u.AuthProvider == providerForMapping && u.AuthProviderUserId == rawSenderValue,
                                    cancellationToken: context.HttpContext.RequestAborted);

                        if (mappedUser != null)
                        {
                            _logger.LogDebug(
                                "SenderId GUID {ParsedGuid} has no matching User.Id; resolved via AuthProviderUserId='{RawValue}' to userId={MappedId} for {Method} {Endpoint}",
                                senderId, rawSenderValue, mappedUser.Id, method, endpoint);
                            senderId = mappedUser.Id;
                        }
                        else
                        {
                            _logger.LogWarning(
                                "SenderId GUID {ParsedGuid} (raw='{RawValue}') does not match any User.Id or AuthProviderUserId. " +
                                "The client may be sending the wrong user identifier. " +
                                "Ensure the client uses the server-assigned internal User GUID for {Method} {Endpoint}.",
                                senderId, rawSenderValue, method, endpoint);
                            context.Result = new BadRequestObjectResult(new
                            {
                                Error = "Invalid SenderId",
                                Details = $"No user found for senderId '{rawSenderValue}'. " +
                                          "Use the internal user GUID returned by the server, not the identity provider user ID."
                            });
                            return;
                        }
                    }
                }
            }

            if (!TryGetInt(envelopeElement, new[] { "SenderDeviceId", "senderDeviceId" }, out var senderDeviceId))
            {
                _logger.LogWarning("Invalid SenderDeviceId format in encrypted envelope for {Method} {Endpoint}.", method, endpoint);
                context.Result = new BadRequestObjectResult(new { Error = "Invalid SenderDeviceId format" });
                return;
            }

            Guid recipientId;
            // An empty id counts as missing.
            if (!TryGetGuid(envelopeElement, new[] { "RecipientId", "recipientId" }, out recipientId) || recipientId == Guid.Empty)
            {
                var configuration = context.HttpContext.RequestServices?.GetRequiredService<IConfiguration>() ?? new ConfigurationBuilder().Build();
                var provider = configuration["AuthProviderId"]?.Trim().ToLowerInvariant();
                if (TryGetString(envelopeElement, new[] { "RecipientId", "recipientId" }, out var providerUserId) && !string.IsNullOrWhiteSpace(providerUserId))
                {
                    var mappedUser = string.IsNullOrWhiteSpace(provider)
                        ? null
                        : await _dbContext.UserEntities
                            .AsNoTracking()
                            .FirstOrDefaultAsync(x => x.AuthProvider == provider && x.AuthProviderUserId == providerUserId,
                                cancellationToken: context.HttpContext.RequestAborted);
                    if (mappedUser != null)
                    {
                        recipientId = mappedUser.Id;
                        _logger.LogDebug("RecipientId mapped via AuthProviderUserId: provider={Provider}, value={Value} → {Id}", provider, providerUserId, recipientId);
                    }
                    else
                    {
                        _logger.LogWarning("Invalid RecipientId – no AuthProviderUserId match: provider={Provider}, value={Value} for {Method} {Endpoint}", provider, providerUserId, method, endpoint);
                        context.Result = new BadRequestObjectResult(new { Error = "Invalid RecipientId format" });
                        return;
                    }
                }
                else
                {
                    _logger.LogWarning("Invalid RecipientId format in encrypted envelope for {Method} {Endpoint}.", method, endpoint);
                    context.Result = new BadRequestObjectResult(new { Error = "Invalid RecipientId format" });
                    return;
                }
            }
            else if (recipientId != Guid.Empty)
            {
                var recipientExists = await _dbContext.UserEntities
                    .AsNoTracking()
                    .AnyAsync(u => u.Id == recipientId, cancellationToken: context.HttpContext.RequestAborted);

                if (!recipientExists)
                {
                    if (TryGetString(envelopeElement, new[] { "RecipientId", "recipientId" }, out var rawRecipientValue) && !string.IsNullOrWhiteSpace(rawRecipientValue))
                    {
                        var cfgR = context.HttpContext.RequestServices?.GetRequiredService<IConfiguration>() ?? new ConfigurationBuilder().Build();
                        var providerR = cfgR["AuthProviderId"]?.Trim().ToLowerInvariant();
                        var mappedRecipient = string.IsNullOrWhiteSpace(providerR)
                            ? null
                            : await _dbContext.UserEntities
                                .AsNoTracking()
                                .FirstOrDefaultAsync(u => u.AuthProvider == providerR && u.AuthProviderUserId == rawRecipientValue,
                                    cancellationToken: context.HttpContext.RequestAborted);

                        if (mappedRecipient != null)
                        {
                            _logger.LogDebug(
                                "RecipientId GUID {ParsedGuid} has no matching User.Id; resolved via AuthProviderUserId='{Raw}' to {MappedId} for {Method} {Endpoint}",
                                recipientId, rawRecipientValue, mappedRecipient.Id, method, endpoint);
                            recipientId = mappedRecipient.Id;
                        }
                        else
                        {
                            _logger.LogWarning(
                                "RecipientId GUID {ParsedGuid} (raw='{Raw}') does not match any User.Id or AuthProviderUserId for {Method} {Endpoint}.",
                                recipientId, rawRecipientValue, method, endpoint);
                            context.Result = new BadRequestObjectResult(new
                            {
                                Error = "Invalid RecipientId",
                                Details = $"No user found for recipientId '{rawRecipientValue}'."
                            });
                            return;
                        }
                    }
                }
            }

            if (recipientId == Guid.Empty)
            {
                try
                {
                    JsonElement recipProp;
                    var kindInfo = "<not-present>";
                    var rawValue = "<not-present>";
                    if (TryGetPropertyCaseInsensitive(envelopeElement, "RecipientId", out recipProp) || TryGetPropertyCaseInsensitive(envelopeElement, "recipientId", out recipProp))
                    {
                        kindInfo = recipProp.ValueKind.ToString();
                        try { rawValue = (recipProp.ValueKind == JsonValueKind.String) ? (recipProp.GetString() ?? recipProp.GetRawText()) : recipProp.GetRawText(); } catch { rawValue = recipProp.GetRawText(); }
                        if (rawValue != null && rawValue.Length > 1000) rawValue = rawValue.Substring(0, 1000) + "...(truncated)";
                    }

                    var props = new StringBuilder();
                    var firstP = true;
                    if (envelopeElement.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var p in envelopeElement.EnumerateObject())
                        {
                            if (!firstP) props.Append(", ");
                            firstP = false;
                            props.AppendFormat("{0}:{1}", p.Name, p.Value.ValueKind);
                            if (props.Length > 1000) { props.Append("...(truncated)"); break; }
                        }
                    }

                    _logger.LogWarning("RecipientId is Guid.Empty for {Method} {Endpoint}. RecipientId raw='{RecipientRaw}', ValueKind={ValueKind}. Envelope props: {Props}", method, endpoint, rawValue, kindInfo, props.ToString());
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Failed to produce diagnostic info for empty RecipientId for {Method} {Endpoint}", method, endpoint);
                }
            }

            if (!TryGetInt(envelopeElement, new[] { "RecipientDeviceId", "recipientDeviceId" }, out var recipientDeviceId))
            {
                _logger.LogWarning("Invalid RecipientDeviceId format in encrypted envelope for {Method} {Endpoint}.", method, endpoint);
                context.Result = new BadRequestObjectResult(new { Error = "Invalid RecipientDeviceId format" });
                return;
            }

            if (!TryGetInt(envelopeElement, new[] { "MessageType", "messageType" }, out var messageType))
            {
                _logger.LogWarning("Invalid MessageType format in encrypted envelope for {Method} {Endpoint}.", method, endpoint);
                context.Result = new BadRequestObjectResult(new { Error = "Invalid MessageType format" });
                return;
            }

            if (!TryGetString(envelopeElement, new[] { "Ciphertext", "ciphertext" }, out var ciphertext) || string.IsNullOrWhiteSpace(ciphertext))
            {
                _logger.LogWarning("Missing or invalid Ciphertext in encrypted envelope for {Method} {Endpoint}.", method, endpoint);
                context.Result = new BadRequestObjectResult(new { Error = "Invalid Ciphertext" });
                return;
            }

            // Some clients don't send a timestamp.
            DateTimeOffset timestamp;
            if (!TryGetDateTimeOffset(envelopeElement, new[] { "Timestamp", "timestamp" }, out timestamp))
            {
                timestamp = DateTimeOffset.UtcNow;
            }

            var envelope = new EncryptedEnvelope
            {
                SenderId = senderId,
                SenderDeviceId = senderDeviceId,
                RecipientId = recipientId,
                RecipientDeviceId = recipientDeviceId,
                MessageType = messageType,
                Ciphertext = ciphertext,
                Timestamp = timestamp
            };

            _logger.LogInformation("Processing encrypted request from SenderId: {SenderId}, DeviceId: {DeviceId} for {Method} {Endpoint}", envelope.SenderId, envelope.SenderDeviceId, method, endpoint);

            string? decryptedBody;
            try
            {
                decryptedBody = await _encryptionService.DecryptAsync(envelope, GetDeviceOwnerId(context.HttpContext), cancellationToken);
                if (decryptedBody == null)
                {
                    // Only for a better log message
                    bool sessionExists = false;
                    try
                    {
                        sessionExists = await _encryptionService.HasActiveSessionAsync(
                            envelope.SenderId, envelope.SenderDeviceId, cancellationToken);
                    }
                    catch (Exception sessionEx)
                    {
                        _logger.LogDebug(sessionEx,
                            "Could not check session existence after decryption failure (SenderId={SenderId}, DeviceId={DeviceId})",
                            envelope.SenderId, envelope.SenderDeviceId);
                    }

                    _logger.LogWarning(
                        "Decryption returned null for {Method} {Endpoint} from SenderId={SenderId}, DeviceId={SenderDeviceId}, " +
                        "MessageType={MessageType}, SessionExists={SessionExists}. " +
                        "Diagnose: {Diagnosis}",
                        method, endpoint, envelope.SenderId, envelope.SenderDeviceId,
                        envelope.MessageType, sessionExists,
                        sessionExists
                            ? "Session found but decryption failed – possible key mismatch, corrupted ciphertext, or wrong message type."
                            : "No active session found – client must send a PreKey message (type 3) first to establish a session.");

                    context.HttpContext.Response.Headers["X-E2EE-Reset"] = "true";
                    context.Result = new BadRequestObjectResult(new {
                        Error = "Decryption failed",
                        Details = "Unable to decrypt message. Ensure server device is properly configured and E2EE session is initialized."
                    });
                    return;
                }
            }
            catch (EncryptionValidationException ex)
            {
                _logger.LogWarning("Decryption failed with validation error: {Message}", ex.Message);
                context.HttpContext.Response.Headers["X-E2EE-Reset"] = "true";
                context.Result = new BadRequestObjectResult(new {
                    Error = "Decryption failed",
                    Details = ex.Message
                });
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during decryption for {Method} {Endpoint} from SenderId={SenderId}, DeviceId={SenderDeviceId}",
                    method, endpoint, envelope.SenderId, envelope.SenderDeviceId);
                context.HttpContext.Response.Headers["X-E2EE-Reset"] = "true";
                context.Result = new BadRequestObjectResult(new {
                    Error = "Decryption failed",
                    Details = "An unexpected error occurred during decryption"
                });
                return;
            }

            _logger.LogDebug("Decryption successful for {Method} {Endpoint}.", method, endpoint);
            LogSensitiveBody(decryptedBody, method, endpoint);

            context.HttpContext.Items[DecryptedBodyKey] = decryptedBody;
            context.HttpContext.Items[SenderInfoKey] = (envelope.SenderId, envelope.SenderDeviceId);

            // An encrypted upload is unpacked here, so that the controllers get the original bytes.
            if (TryUnwrapBinaryUpload(decryptedBody, out var uploadBytes, out var uploadContentType, _logger))
            {
                _logger.LogInformation(
                    "Binary upload detected for {Method} {Endpoint}: contentType={ContentType}, size={Size}",
                    method, endpoint, uploadContentType, uploadBytes.Length);

                context.HttpContext.Request.Body = new MemoryStream(uploadBytes);
                context.HttpContext.Request.ContentLength = uploadBytes.Length;
                context.HttpContext.Request.ContentType = uploadContentType;
            }
            else
            {
                var decryptedBytes = Encoding.UTF8.GetBytes(decryptedBody);
                context.HttpContext.Request.Body = new MemoryStream(decryptedBytes);
                context.HttpContext.Request.ContentLength = decryptedBytes.Length;
                context.HttpContext.Request.ContentType = "application/json";
            }

            await next();
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Invalid JSON format in encrypted envelope for {Method} {Endpoint}.", method, endpoint);
            context.Result = new BadRequestObjectResult(new { Error = "Invalid envelope format" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error processing encrypted request for {Method} {Endpoint}.", method, endpoint);
            context.Result = new StatusCodeResult(StatusCodes.Status500InternalServerError);
        }
    }

    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        var endpoint = context.HttpContext.Request.Path;
        var method = context.HttpContext.Request.Method;

        if (!context.HttpContext.Items.TryGetValue(SenderInfoKey, out var senderInfoObj))
        {
            _logger.LogDebug("No encryption was requested for {Method} {Endpoint}, the response is not encrypted.", method, endpoint);
            await next();
            return;
        }

        var (senderId, senderDeviceId) = ((Guid, int))senderInfoObj!;

        try
        {
            var originalBodyStream = context.HttpContext.Response.Body;
            using var responseBody = new MemoryStream();
            context.HttpContext.Response.Body = responseBody;

            await next();

            // Read as bytes, because text decoding would damage PDFs and images.
            responseBody.Seek(0, SeekOrigin.Begin);
            var rawResponseBytes = responseBody.ToArray();

            var responseStatus = context.HttpContext.Response.StatusCode;

            // Some file results only set the header.
            var responseContentType = context.HttpContext.Response.ContentType
                ?? context.HttpContext.Response.Headers.ContentType.FirstOrDefault()
                ?? string.Empty;

            var isBinaryResponse = IsBinaryContentType(responseContentType);

            _logger.LogDebug(
                "Response for {Method} {Endpoint}: status={Status}, bytes={Bytes}, contentType='{ContentType}', isBinary={IsBinary}",
                method, endpoint, responseStatus,
                rawResponseBytes.Length, responseContentType, isBinaryResponse);

            if (responseStatus >= 400)
            {
                _logger.LogWarning("Downstream produced non-success response {Status} for {Method} {Endpoint}. ResponseContentLength={Length}, ContentType={ContentType}", responseStatus, method, endpoint, rawResponseBytes.Length, responseContentType);
            }

            if (rawResponseBytes.Length == 0)
            {
                _logger.LogDebug("The response for {Method} {Endpoint} is empty, nothing to encrypt.", method, endpoint);
                responseBody.Seek(0, SeekOrigin.Begin);
                await responseBody.CopyToAsync(originalBodyStream);
                return;
            }

            // Files are encrypted with AES-256-GCM, and only the small key goes through Signal.
            string signalPlaintext;
            string? aesCiphertextB64 = null;
            string? attachmentContentType = null;

            if (isBinaryResponse)
            {
                _logger.LogInformation(
                    "Binary response detected for {Method} {Endpoint}: contentType={ContentType}, size={Size}. Applying AES-256-GCM + Signal key encapsulation.",
                    method, endpoint, responseContentType, rawResponseBytes.Length);

                (signalPlaintext, aesCiphertextB64, attachmentContentType) =
                    EncryptBinaryAttachment(rawResponseBytes, responseContentType);
            }
            else
            {
                signalPlaintext = Encoding.UTF8.GetString(rawResponseBytes);

                _logger.LogInformation("Preparing to encrypt response for SenderId: {SenderId}, DeviceId: {DeviceId} for {Method} {Endpoint}. Status={Status}", senderId, senderDeviceId, method, endpoint, responseStatus);

                // The key is never logged, not even with sensitive logging.
                if (SensitiveLogging.Enabled && context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<SensitiveResponseAttribute>() is null)
                {
                    _logger.LogDebug("Response headers: {Headers}", context.HttpContext.Response.Headers);
                    _logger.LogDebug("Response payload before encryption: {Payload}", signalPlaintext);
                }
            }

            var encryptedResponse = await _encryptionService.EncryptAsync(senderId, senderDeviceId, signalPlaintext, GetDeviceOwnerId(context.HttpContext));

            context.HttpContext.Response.Body = originalBodyStream;

            if (!encryptedResponse.Success)
            {
                _logger.LogWarning("Encryption failed for SenderId: {SenderId}, DeviceId: {DeviceId} for {Method} {Endpoint}. Error: {Error}. Original response status: {Status}, content-length: {Length}", senderId, senderDeviceId, method, endpoint, encryptedResponse.Error, responseStatus, rawResponseBytes.Length);
                _logger.LogDebug("Encryption failure details: ServerDeviceId={ServerDeviceId}, MessageType={MessageType}", encryptedResponse.ServerDeviceId, encryptedResponse.MessageType);

                context.HttpContext.Response.StatusCode = 503;
                context.HttpContext.Response.ContentType = "application/json";
                string? senderProviderUserId = null;
                try
                {
                    var user = await _dbContext.UserEntities.AsNoTracking().FirstOrDefaultAsync(u => u.Id == senderId, context.HttpContext.RequestAborted);
                    senderProviderUserId = user?.AuthProviderUserId;
                }
                catch
                {
                    senderProviderUserId = null;
                }

                var errorJson = JsonSerializer.Serialize(new { error = encryptedResponse.Error, success = false, serverDeviceId = encryptedResponse.ServerDeviceId, messageType = encryptedResponse.MessageType, senderId = senderProviderUserId }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
                await context.HttpContext.Response.WriteAsync(errorJson);
                return;
            }

            context.HttpContext.Response.ContentType = "application/x-e2ee+json";

            string? senderProviderUserIdSuccess = null;
            try
            {
                var user = await _dbContext.UserEntities.AsNoTracking().FirstOrDefaultAsync(u => u.Id == senderId, context.HttpContext.RequestAborted);
                senderProviderUserIdSuccess = user?.AuthProviderUserId;
            }
            catch
            {
                senderProviderUserIdSuccess = null;
            }

            var encryptedJson = JsonSerializer.Serialize(new
            {
                encryptedResponse.Success,
                encryptedResponse.Payload,
                encryptedResponse.Error,
                encryptedResponse.MessageType,
                encryptedResponse.ServerDeviceId,
                senderId = senderProviderUserIdSuccess,
                type = aesCiphertextB64 != null ? "binary_attachment" : (string?)null,
                contentType = attachmentContentType,
                attachment = aesCiphertextB64 != null
                    ? new { ciphertext = aesCiphertextB64 }
                    : (object?)null,
            }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

            _logger.LogInformation("Sending encrypted response for {Method} {Endpoint}. Status before sending: {Status}", method, endpoint, responseStatus);

            // The original length no longer matches the encrypted response.
            var encryptedBytes = Encoding.UTF8.GetBytes(encryptedJson);
            context.HttpContext.Response.Headers.Remove("Content-Length");
            context.HttpContext.Response.ContentLength = encryptedBytes.Length;

            await context.HttpContext.Response.Body.WriteAsync(encryptedBytes, 0, encryptedBytes.Length, context.HttpContext.RequestAborted);

            _logger.LogDebug("Response encrypted and sent for {Method} {Endpoint}.", method, endpoint);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to encrypt response for SenderId: {SenderId}, DeviceId: {DeviceId} for {Method} {Endpoint}", senderId, senderDeviceId, method, endpoint);

            throw;
        }
    }

    // True for content that must not be decoded as text.
    private static bool IsBinaryContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType)) return false;
        var ct = contentType.Split(';')[0].Trim().ToLowerInvariant();
        return ct is
            "application/pdf"
            or "application/octet-stream"
            or "image/png"
            or "image/jpeg"
            or "image/gif"
            or "image/webp"
            or "image/svg+xml"
            or "application/zip"
            or "application/x-zip-compressed"
            or "application/msword"
            or "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
            or "application/vnd.ms-excel"
            or "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    }

    // Encrypts with AES-256-GCM and returns the key material, the encrypted data and the content type.
    private static (string keyMaterialJson, string ciphertextB64, string normalizedContentType)
        EncryptBinaryAttachment(byte[] rawBytes, string contentType)
    {
        var aesKey = RandomNumberGenerator.GetBytes(32);
        var nonce  = RandomNumberGenerator.GetBytes(12);
        var tag    = new byte[16];
        var cipher = new byte[rawBytes.Length];

        using var aesGcm = new AesGcm(aesKey, tagSizeInBytes: 16);
        aesGcm.Encrypt(nonce, rawBytes, cipher, tag);

        // Only this key material goes through Signal.
        var keyMaterialJson = JsonSerializer.Serialize(new
        {
            key   = Convert.ToBase64String(aesKey),
            nonce = Convert.ToBase64String(nonce),
            tag   = Convert.ToBase64String(tag),
            size  = rawBytes.Length,
        });

        var normalizedCt = contentType.Split(';')[0].Trim();
        return (keyMaterialJson, Convert.ToBase64String(cipher), normalizedCt);
    }

    // Decrypts an upload if the text is a binary_upload envelope.
    private static bool TryUnwrapBinaryUpload(
        string? json,
        out byte[] rawBytes,
        out string contentType,
        ILogger logger)
    {
        rawBytes    = Array.Empty<byte>();
        contentType = "application/octet-stream";

        if (string.IsNullOrWhiteSpace(json)) return false;

        try
        {
            using var doc  = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (!root.TryGetProperty("__type", out var typeProp)
                || typeProp.GetString() != "binary_upload")
            {
                return false;
            }

            var keyBytes      = Convert.FromBase64String(root.GetProperty("key").GetString()!);
            var nonce         = Convert.FromBase64String(root.GetProperty("nonce").GetString()!);
            var tag           = Convert.FromBase64String(root.GetProperty("tag").GetString()!);
            var cipherBytes   = Convert.FromBase64String(root.GetProperty("ciphertext").GetString()!);

            if (root.TryGetProperty("contentType", out var ctProp))
                contentType = ctProp.GetString() ?? contentType;

            rawBytes = new byte[cipherBytes.Length];
            using var aesGcm = new AesGcm(keyBytes, tagSizeInBytes: 16);
            aesGcm.Decrypt(nonce, cipherBytes, tag, rawBytes);

            return true;
        }
        catch (Exception ex)
        {
            // Not a binary_upload envelope
            logger.LogDebug(ex, "TryUnwrapBinaryUpload: not a binary_upload envelope or decryption failed");
            return false;
        }
    }
}

public static class EncryptedRequestExtensions
{
    private const string DecryptedBodyKey = "DecryptedBody";
    private const string SenderInfoKey = "E2EE_SenderInfo";

    public static string? GetDecryptedBody(this HttpContext context) =>
        context.Items.TryGetValue(DecryptedBodyKey, out var body) ? body as string : null;

    public static (Guid SenderId, int DeviceId)? GetSenderInfo(this HttpContext context)
    {
        if (context.Items.TryGetValue(SenderInfoKey, out var info))
        {
            return ((Guid, int))info!;
        }
        return null;
    }

    public static T? GetDecryptedBody<T>(this HttpContext context)
    {
        var body = context.GetDecryptedBody();
        if (body == null) return default;
        return JsonSerializer.Deserialize<T>(body, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
    }
}
