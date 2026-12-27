using API.Queries;
using HVO.Domain;
using MediatR;
using OpenSearch.Client;

namespace API.Controllers.CsvExport.Resolver;

public sealed class TemplateVersionResolver
{
    private readonly string TemplateBucketName;

    private readonly IOpenSearchClient _openSearchClient;
    private readonly IMediator _mediator;

    public TemplateVersionResolver(
        IOpenSearchClient openSearchClient,
        IMediator mediator,
        IConfiguration? configuration = null)
    {
        _openSearchClient = openSearchClient;
        _mediator = mediator;
        // Some storage providers only offer one bucket with a fixed name.
        TemplateBucketName = configuration?["TemplatesBucketName"] ?? "templates";
    }

    public async Task<TemplateOwner?> ResolveAsync(
        string templateId,
        int templateVersion,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(templateId))
        {
            throw new ArgumentException(
                "Die Vorlagen-ID darf nicht leer sein.",
                nameof(templateId));
        }

        var response =
            await _openSearchClient.SearchAsync<TemplateOwner>(
                search => search
                    .Index("templates")
                    .Size(1)
                    .Query(query => query
                        .Ids(ids => ids.Values(templateId))),
                cancellationToken);

        if (!response.IsValid || response.Hits.Count == 0)
        {
            return null;
        }

        var hit = response.Hits.First();
        var latestTemplate = hit.Source;
        latestTemplate.Id = hit.Id;

        if (templateVersion > latestTemplate.version)
        {
            return null;
        }

        if (templateVersion == latestTemplate.version)
        {
            return latestTemplate;
        }

        return await _mediator.Send(
            new QueryArchivedTemplateBasedOnVersion(
                TemplateBucketName,
                templateId,
                templateVersion),
            cancellationToken);
    }
}