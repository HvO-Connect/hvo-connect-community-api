using Asp.Versioning;
using HVO.Domain.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace API.Controllers;
[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/regex")]

public class RegexController(ILogger<ProtocolController> logger) : ControllerBase
{
    [HttpGet, Route(""), Authorize]
    public IActionResult Get(HttpClient client)
    {
        var regexes = Regexes.GetRegexes();
        return Ok(regexes);
    }
}
