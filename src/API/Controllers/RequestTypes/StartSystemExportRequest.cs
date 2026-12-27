namespace API.Controllers.RequestTypes;

public record StartSystemExportRequest(
    // "groups" (default) or "all"
    string? Scope,
    DateTimeOffset? DateFrom,
    DateTimeOffset? DateTo,
    // Default: true
    bool? IncludeTemplates,
    // Default: true
    bool? IncludeProtocols
);
