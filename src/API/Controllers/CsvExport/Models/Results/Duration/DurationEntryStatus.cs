namespace API.Controllers.CsvExport.Models.Results;

public enum DurationEntryStatus
{
    Counted,
    FieldMissing,
    ValueMissing,
    InvalidValue,
    EndBeforeBegin
}
