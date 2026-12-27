namespace API.Models;

// Result of an import
public record ImportResultDto(
    bool Success,
    string? Error,
    ImportCountsDto Counts
);

public record ImportCountsDto(
    int UsersUpserted,
    int GroupsUpserted,
    int RolesUpserted,
    int ProtocolsReindexed,
    int TemplatesReindexed,
    int MinioObjectsWritten
);
