namespace API.Controllers.RequestTypes;

public record UpdateVehicleRequest(
    string Fahrzeugkennung,
    string Kennzeichen,
    Guid? ResponsibleUserId,
    DateTimeOffset? NextMonthEndCheckDueDate,
    bool IsSharedWithSubgroups);
