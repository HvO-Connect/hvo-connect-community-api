namespace API.Controllers.CsvExport.Models.Results;

public sealed record CsvExportResult(
    byte[] Content,
    string FileName,
    string ContentType);