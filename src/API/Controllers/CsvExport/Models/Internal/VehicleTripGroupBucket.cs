namespace API.Controllers.CsvExport.Models.Internal;

// The trip log of one vehicle. The export creates one file per vehicle.
public sealed class VehicleTripGroupBucket
{
    public required Guid GroupId { get; init; }
    public required string GroupName { get; init; }
    public required Guid VehicleId { get; init; }
    public required string Fahrzeugkennung { get; init; }
    public required string Kennzeichen { get; init; }
    public int? CurrentOdometerKm { get; init; }
    public required IReadOnlyList<ResolvedVehicleTrip> Trips { get; init; }
}
