namespace API.Controllers.RequestTypes;

public record CreateVehicleRequest(
    string Fahrzeugkennung,
    string Kennzeichen,
    Guid? ResponsibleUserId,
    int? InitialOdometerKm,
    bool IsSharedWithSubgroups = false);
