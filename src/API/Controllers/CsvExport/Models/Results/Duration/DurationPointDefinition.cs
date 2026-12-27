using API.Controllers.CsvExport.Models.Internal;

namespace API.Controllers.CsvExport.Models.Results;

public sealed record DurationPointDefinition(
    ResolvedFieldDefinition TimeField,
    string? TimeStatus,
    ResolvedFieldDefinition DateField);
