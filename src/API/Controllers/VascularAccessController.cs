using API.Controllers.ResponseTypes;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace API.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/vascular-access")]
public class VascularAccessController : ControllerBase
{
    private static readonly Lazy<VascularAccessCatalogResponse> Catalog = new(VascularAccessCatalogResponse.Create);

    [HttpGet, Route("catalog"), Authorize]
    public ActionResult<VascularAccessCatalogResponse> GetCatalog() => Ok(Catalog.Value);
}
