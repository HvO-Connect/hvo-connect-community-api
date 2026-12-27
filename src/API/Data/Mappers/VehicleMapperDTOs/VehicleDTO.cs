namespace API.Data.Mappers.VehicleMapperDTOs;

public record VehicleDTO(
    Guid Id,
    Guid GroupId,
    string Fahrzeugkennung,
    string Kennzeichen,
    Guid? ResponsibleUserId,
    int? InitialOdometerKm,
    int? CurrentOdometerKm,
    DateTimeOffset? NextMonthEndCheckDueDate,
    DateTimeOffset? LastMonthEndCheckAt,
    Guid? LastMonthEndCheckByUserId,
    bool IsAvailable,
    string? UnavailableReason,
    DateTimeOffset? UnavailableSince,
    bool IsArchived,
    bool IsSharedWithSubgroups);
