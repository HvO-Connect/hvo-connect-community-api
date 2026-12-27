namespace API.Controllers.CsvExport.Models.Requests;

// The trip log belongs to a group and has no template, unlike the other exports.
public sealed class VehicleTripStatisticCsvRequest
{
    public required Guid GroupId { get; init; }

    public required DateTimeOffset StartTime { get; init; }

    public required DateTimeOffset EndTime { get; init; }

    public bool OnlyOwnGroup { get; init; }
}
