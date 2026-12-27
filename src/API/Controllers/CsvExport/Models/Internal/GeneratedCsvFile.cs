using API.Controllers.CsvExport.Writer;

namespace API.Controllers.CsvExport.Models.Internal;

public sealed record GeneratedCsvFile(
    string FileName,
    byte[] Content,
    CsvDocument? Document = null);
