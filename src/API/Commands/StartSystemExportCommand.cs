using API.Data;
using API.Models;
using MediatR;

namespace API.Commands;

// Starts a system export.
public sealed record StartSystemExportCommand(
    UserEntity RequestingUser,
    string Scope,
    DateTimeOffset? DateFrom,
    DateTimeOffset? DateTo,
    bool IncludeProtocols,
    bool IncludeTemplates
) : IRequest<ExportMetaDto>;
