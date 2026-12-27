namespace API.Controllers.CsvExport.Models.Requests;

public sealed class DurationPointRequest
{
    public required string TimeFieldId { get; init; }

    public string? TimeStatus { get; init; }

    public required string DateFieldId { get; init; }
}
