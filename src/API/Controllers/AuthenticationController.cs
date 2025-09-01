using System.Text.Json;
using Asp.Versioning;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace API.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/auth")]
public class AuthenticationController : ControllerBase
{
    private readonly IConfiguration _configuration;

    public AuthenticationController(IConfiguration configuration)
    {
        _configuration = configuration;
    }


    [HttpGet, Route("info"), Authorize]
    public ActionResult<string> Info()
    {
        var claims = User.Claims
            .GroupBy(c => c.Type, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.Select(c => c.Value).Distinct(StringComparer.Ordinal).Take(2).Count() == 1
                    ? (object)g.First().Value
                    : g.Select(c => c.Value).Distinct(StringComparer.Ordinal).ToList()
                , StringComparer.Ordinal);

        return Ok(JsonSerializer.Serialize(claims));
    }
}
