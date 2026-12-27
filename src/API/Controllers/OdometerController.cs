using API.Models;
using API.Data;
using API.Filters;
using Asp.Versioning;
using HVO.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpenSearch.Client;
using Microsoft.EntityFrameworkCore;
using HVO.Domain.Data;

namespace API.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/odometer"), Authorize]
[EncryptedRequest(Required = true)]
public partial class OdometerController : ControllerBase
{
    private readonly ILogger<OdometerController> _logger;
    private readonly IOpenSearchClient _osClient;
    private readonly ApplicationDbContext _dbContext;

    public OdometerController(ILogger<OdometerController> logger, IOpenSearchClient osClient, ApplicationDbContext dbContext)
    {
        _logger = logger;
        _osClient = osClient;
        _dbContext = dbContext;
    }

    [HttpGet, Authorize, Route("last")]
    public async Task<IActionResult> GetLast([FromQuery] string templateId, [FromQuery] string vehicle)
    {
        var getLoggedInUserResult = await this.HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!getLoggedInUserResult.IsSuccessful)
        {
            return getLoggedInUserResult.Error switch
            {
                ApiContextExtensions.ErrorCodes.NotFound => NotFound("User not found"),
                ApiContextExtensions.ErrorCodes.Unauthorized => NotFound("User not authorized"),
                ApiContextExtensions.ErrorCodes.ClaimMissing or ApiContextExtensions.ErrorCodes.InvalidClaim =>
                    Problem("Incorrect IdP-Configuration.", statusCode: 500),
                _ => Problem("Unknown error", statusCode: 500),
            };
        }

        var foundUser = getLoggedInUserResult.Value;

        if (string.IsNullOrWhiteSpace(templateId))
            return BadRequest("templateId is required");

        vehicle ??= string.Empty;

        var resp = await _osClient.SearchAsync<TemplateOwner>(s => s
            .Index("templates")
            .Size(1)
            .Query(q => q.Ids(i => i.Values(templateId))),
            HttpContext.RequestAborted);

        if (!resp.IsValid)
        {
            return BadRequest("Invalid Request");
        }

        if (resp.Hits.Count == 0)
        {
            return NotFound("Document could not be found");
        }

        var hit = resp.Hits.First();
        var templateOwner = hit.Source;
        templateOwner.Id = hit.Id;

        // Same checks as in TemplateController.Get: owner, access through the parent group, permission in the group.
        var isOwner = string.Equals(templateOwner.userID, foundUser.Id.ToString(), StringComparison.Ordinal);
        if (!isOwner)
        {
            var userGroupGuids = foundUser.GroupRoles.Select(gr => gr.Group.Id).ToList();
            var allowedViaView = await _dbContext.GroupParentChildLinks
                .AsNoTracking()
                .Where(l => userGroupGuids.Contains(l.ChildId) && (
                    (l.AllowedTemplateIdsToView != null && l.AllowedTemplateIdsToView.Contains(templateId))
                ))
                .AnyAsync(HttpContext.RequestAborted);

            if (!allowedViaView)
            {
                var templateGroupGuids = templateOwner.groupID
                    .SelectMany(entry => entry.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    .Select(part => { Guid g; return Guid.TryParse(part.Trim(), out g) ? g : Guid.Empty; })
                    .Where(g => g != Guid.Empty)
                    .ToList();

                var authorizedGroupIds = GroupAccessHelper.GetAuthorizedGroupIds(
                    foundUser,
                    requiredGroupPermissions: new[] { PermissionIdentifiers.ReadTemplates },
                    dbContext: _dbContext,
                    includeArchivedGroups: true
                );

                var hasAccess = templateGroupGuids.Any(g => authorizedGroupIds.Contains(g));
                if (!hasAccess)
                    return Forbid();
            }
        }

        var odometerElement = templateOwner.templateModel.Schema
            .SelectMany(s => s.Elements ?? new List<Element>())
            .FirstOrDefault(e => string.Equals(e.Type, "Odometer", StringComparison.OrdinalIgnoreCase)
                                  && (e.Options == null || e.Options.Any(opt => string.Equals(opt?.Trim(), vehicle?.Trim(), StringComparison.OrdinalIgnoreCase))));

        if (odometerElement == null)
        {
            return Ok(new { value = string.Empty });
        }

        var decodedVehicle = Uri.UnescapeDataString(vehicle ?? string.Empty).Trim();
        string lastEnd = string.Empty;

        // With a vehicle: read its last value from the index.
        if (!string.IsNullOrWhiteSpace(decodedVehicle))
        {
            var vehicleForId = API.Helpers.IdEscaper.EscapeForId(decodedVehicle);
            if (!string.IsNullOrWhiteSpace(vehicleForId))
            {
                var docId = $"{templateId}-{odometerElement.ID}-{vehicleForId}";
                try
                {
                    var getResp = await _osClient.GetAsync<OdometerEndValue>(docId, g => g.Index("odometerendvalues"), HttpContext.RequestAborted);
                    if (getResp != null && getResp.Found && getResp.Source != null)
                    {
                        lastEnd = getResp.Source.End ?? string.Empty;
                        return Ok(new { value = lastEnd });
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Error reading odometer end value for doc {DocId}", docId);
                    return Problem("Error while reading odometer values", statusCode: 500);
                }
            }

            return Ok(new { value = string.Empty });
        }

        // Without a vehicle: the latest value of all vehicles.
        try
        {
            var searchResp = await _osClient.SearchAsync<OdometerEndValue>(s => s
                .Index("odometerendvalues")
                .Size(1)
                .Sort(ss => ss.Descending(f => f.usedLastAtDate))
                .Query(q => q.Bool(b => b
                    .Filter(
                        f => f.Term(t => t.Field(ff => ff.TemplateId).Value(templateId)),
                        f => f.Term(t => t.Field(ff => ff.ElementId).Value(odometerElement.ID))
                    )
                ))
            , HttpContext.RequestAborted);

            if (searchResp != null && searchResp.IsValid && searchResp.Documents.Any())
            {
                lastEnd = searchResp.Documents.First().End ?? string.Empty;
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Error searching odometer end values for template {TemplateId}", templateId);
            return Problem("Error while searching odometer values", statusCode: 500);
        }

        return Ok(new { value = lastEnd });
    }
}
