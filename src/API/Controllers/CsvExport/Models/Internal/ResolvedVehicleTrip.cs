namespace API.Controllers.CsvExport.Models.Internal;

// One row of the trip log. Start and end are local times without a time zone.
public sealed class ResolvedVehicleTrip
{
    public required DateTime UsageStart { get; init; }
    public required DateTime UsageEnd { get; init; }
    public required string Purpose { get; init; }
    public required string DriverName { get; init; }
    public string? CoDriverName { get; init; }
    public required int StartKm { get; init; }
    public required int EndKm { get; init; }
    public required int DrivenKm { get; init; }
}
