namespace API.Controllers.CsvExport.Models.Results;

public sealed record DurationIssue(
    DurationPart Part,
    DurationEntryStatus Reason);
