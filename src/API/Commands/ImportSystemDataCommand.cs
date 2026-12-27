using API.Models;
using MediatR;

namespace API.Commands;

// Imports a system export archive.
public sealed record ImportSystemDataCommand(
    // Password of the ZIP that the owner got by e-mail.
    string Password,
    // Name of the export in MinIO, if it is not uploaded.
    string? ExportObjectName,
    // Content of an uploaded export.
    byte[]? FileBytes
) : IRequest<ImportResultDto>;
