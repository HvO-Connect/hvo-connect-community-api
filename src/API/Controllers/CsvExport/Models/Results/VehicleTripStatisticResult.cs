using API.Controllers.CsvExport.Models.Internal;

namespace API.Controllers.CsvExport.Models.Results;

public sealed class VehicleTripStatisticResult
{
    public required Guid GroupId { get; init; }
    public required string GroupName { get; init; }
    public required Guid VehicleId { get; init; }
    public required string Fahrzeugkennung { get; init; }
    public required string Kennzeichen { get; init; }
    public int? CurrentOdometerKm { get; init; }

    public required DateTimeOffset StartTime { get; init; }
    public required DateTimeOffset EndTime { get; init; }

    public required int TripCount { get; init; }
    public required int TotalKm { get; init; }
    public required double AveragePerMonth { get; init; }

    public required IReadOnlyList<ResolvedVehicleTrip> Trips { get; init; }
}
