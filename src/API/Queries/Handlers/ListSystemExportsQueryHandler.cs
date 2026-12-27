using API.Models;
using API.Queries;
using API.Services.Export;
using MediatR;

namespace API.Queries.Handlers;

public sealed class ListSystemExportsQueryHandler
    : IRequestHandler<ListSystemExportsQuery, List<ExportMetaDto>>
{
    private readonly IExportStorageService _storageService;

    public ListSystemExportsQueryHandler(IExportStorageService storageService)
    {
        _storageService = storageService;
    }

    public Task<List<ExportMetaDto>> Handle(ListSystemExportsQuery request, CancellationToken ct)
        => _storageService.ListObjectsAsync(request.OwnerIdFilter, ct);
}
