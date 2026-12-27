using API.Filters;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace API.Docs;

// Adds the binary content type, the E2EE headers and the 415 response to the OpenAPI description.
public sealed class E2eeBinaryOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        var hasFilter = context.Description.ActionDescriptor.FilterDescriptors
            .Any(fd => fd.Filter is E2eeBinaryRequestAttribute ||
                       fd.Filter is IFilterFactory f && f.GetType() == typeof(E2eeBinaryRequestAttribute));

        if (!hasFilter)
            return Task.CompletedTask;

        operation.RequestBody ??= new OpenApiRequestBody { Required = false };
        operation.RequestBody.Content.TryAdd(
            E2eeBinaryRequestFilter.BinaryContentType,
            new OpenApiMediaType
            {
                Schema = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    Format = "binary",
                    Description =
                        "Raw binary libsignal PreKeyWhisperMessage blob. " +
                        "Use this content-type together with the X-E2EE-* headers for session-initialising (MessageType=3) messages."
                }
            });

        operation.Parameters ??= new List<IOpenApiParameter>();

        var e2eeHeaders = new[]
        {
            (E2eeBinaryRequestFilter.HeaderMessageType,
             "E2EE message type. 1 = PreKey (legacy), 2 = Normal DRA, 3 = PreKeyWhisperMessage (session-init). " +
             "Required when Content-Type is application/x-e2ee-binary."),
            (E2eeBinaryRequestFilter.HeaderSenderId,
             "Sender user-id (UUID). Required for binary E2EE requests."),
            (E2eeBinaryRequestFilter.HeaderSenderDeviceId,
             "Sender device-id (integer). Required for binary E2EE requests."),
            (E2eeBinaryRequestFilter.HeaderRecipientId,
             "Recipient user-id (UUID). Required for binary E2EE requests."),
            (E2eeBinaryRequestFilter.HeaderRecipientDeviceId,
             "Recipient device-id (integer). Required for binary E2EE requests.")
        };

        foreach (var (name, description) in e2eeHeaders)
        {
            if (operation.Parameters.All(p => !string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                operation.Parameters.Add(new OpenApiParameter
                {
                    Name = name,
                    In = ParameterLocation.Header,
                    Required = false,
                    Description = description,
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String }
                });
            }
        }

        if (!operation.Responses.ContainsKey("415"))
        {
            operation.Responses["415"] = new OpenApiResponse
            {
                Description =
                    "Unsupported Media Type – returned when Content-Type is application/json but the request body " +
                    "contains binary data. Switch to Content-Type: application/x-e2ee-binary and include the " +
                    "required X-E2EE-* headers."
            };
        }

        return Task.CompletedTask;
    }
}

