using API.Data;

namespace API.Services.Export;

// Finds everything that belongs to an export, depending on the scope, the user and the date range.
public interface IExportFilterService
{
    Task<ExportFilterResult> GetFilteredDataAsync(
        UserEntity requestingUser,
        string scope,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
        bool includeProtocols,
        bool includeTemplates,
        CancellationToken ct = default);
}

public sealed record ExportFilterResult(
    IReadOnlyList<Guid> GroupIds,
    // HiOrg groups of the user
    IReadOnlyList<string> HiorgGroupNames,
    IReadOnlyList<string> ProtocolIds,
    IReadOnlyList<string> TemplateIds
);
