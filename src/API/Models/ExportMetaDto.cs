namespace API.Models;

// An export stored in MinIO
public record ExportMetaDto(
    string ObjectName,
    string OwnerId,
    DateTimeOffset CreatedAt,
    string Scope,
    string? DateFrom,
    string? DateTo,
    string IncludedResources,
    string Status,
    long? ObjectSize
);
