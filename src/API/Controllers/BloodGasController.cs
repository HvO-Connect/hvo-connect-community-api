using API.Controllers.ResponseTypes;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace API.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/blood-gas")]
public class BloodGasController : ControllerBase
{
    private static readonly Lazy<BloodGasCatalogResponse> Catalog = new(BloodGasCatalogResponse.Create);

    [HttpGet, Route("catalog"), Authorize]
    public ActionResult<BloodGasCatalogResponse> GetCatalog() => Ok(Catalog.Value);
}
