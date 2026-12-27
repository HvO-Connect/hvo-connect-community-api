namespace API.Controllers.CsvExport.Models.Requests;

public abstract class CsvStatisticRequestBase
{
    public required string TemplateId { get; init; }

    public bool OnlyOwnGroup { get; init; }
}