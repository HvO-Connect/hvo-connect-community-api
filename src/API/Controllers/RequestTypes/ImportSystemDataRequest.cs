namespace API.Controllers.RequestTypes;

public record ImportSystemDataRequest(
    // Password of the ZIP that the owner got by e-mail.
    string Password,
    // Name of an existing export. Send either this or FileBase64.
    string? ExportObjectName,
    // Content of an export as Base64. Send either this or ExportObjectName.
    string? FileBase64
);
