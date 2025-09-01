using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;

namespace API.Controllers;
[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/meta")]
public class MetadataController : ControllerBase
{
    private readonly IConfiguration _configuration;

    public MetadataController(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    [HttpGet, Route("")]
    public IActionResult Get(HttpClient client)
    {
        return Ok(new
        {
            AuthUrl = _configuration["Authority"] + "protocol/openid-connect/token",
            AuthIssuer = _configuration["Authority"],
            AuthClientId = _configuration["ClientId"],
            AuthClientSecret = _configuration["ClientSecret"],
            AuthLogoutUrl = _configuration["Authority"] + "protocol/openid-connect/logout",
            CertsUrl = _configuration["Authority"] + "protocol/openid-connect/certs"
        });
    }

    [HttpGet, Route("ready")]
        public IActionResult Liveness()
        {
            return NoContent(); // 204
        }
}
