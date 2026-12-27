using API.Models;
using MediatR;

namespace API.Queries;

// With OwnerIdFilter, only the exports of this owner are returned.
public sealed record ListSystemExportsQuery(string? OwnerIdFilter) : IRequest<List<ExportMetaDto>>;
