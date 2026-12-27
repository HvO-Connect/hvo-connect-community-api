using MediatR;

namespace API.Commands;

// Deletes an export object from MinIO.
public sealed record DeleteSystemExportCommand(string ObjectName) : IRequest<bool>;
