using API.Data;
using API.Services.Sharing;
using HVO.Domain;
using HVO.Domain.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpenSearch.Client;

namespace API.Controllers;

public sealed record CreateShareRequest;

public sealed record CreateShareResponse(
    Guid Id,
    string Kennung,
    string Code,
    string Link,
    DateTimeOffset ExpiresAt,
    int MaxDownloads);

public sealed record ShareSummaryResponse(
    Guid Id,
    string Kennung,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    int MaxDownloads,
    int DownloadCount);

public sealed record ShareConfigResponse(bool Enabled, int ValidityMinutes, int MaxDownloads);

// Shares the PDF of an approved protocol through a link with a code. The public part is in PublicShareController.
public partial class ProtocolController
{
    // Tells the app whether sharing is available and which limits apply.
    [HttpGet, Authorize, Route("sharing/config")]
    public ActionResult<ShareConfigResponse> GetSharingConfig([FromServices] Microsoft.Extensions.Options.IOptions<ProtocolSharingOptions> options)
    {
        var o = options.Value;
        return Ok(new ShareConfigResponse(o.IsUsable && _shareService is not null, o.ValidityMinutes, o.MaxDownloads));
    }

    [HttpPost, Authorize, Route("{id}/share")]
    public async Task<ActionResult<CreateShareResponse>> CreateShare([FromRoute] string id,
        [FromBody] CreateShareRequest? request)
    {
        if (_shareService is null || !_shareService.IsEnabled)
            return StatusCode(StatusCodes.Status404NotFound, "Sharing is not enabled on this instance.");

        var (user, userError) = await GetLoggedInUserOrErrorAsync();
        if (user is null)
            return userError!;

        var (protocol, protocolError) = await LoadProtocolForShareAsync(id);
        if (protocol is null)
            return protocolError!;

        var (hasAccess, evalAuth, groupGuids) = await CheckProtocolDownloadAccessAsync(protocol, user);
        if (!hasAccess)
            return Forbid();

        if (protocol.ProtocolModel.State != ProtocolState.Approved)
            return Conflict("Only approved protocols can be shared.");

        var templateOwner = await ResolveTemplateForProtocolAsync(protocol, user, evalAuth, groupGuids);
        if (templateOwner is null)
            return BadRequest("Template not found or not visible.");
        if (!templateOwner.templateModel.AllowSharing)
            return StatusCode(StatusCodes.Status403Forbidden, "Sharing is not allowed for this template.");

        var pdf = await GetSignedPdfFromMinio(id);
        if (pdf is null)
        {
            // The signed PDF can be missing after the approval. Create it now, because an unsigned PDF is never
            // shared.
            try
            {
                await CreateAndStoreSignedPdf(id, protocol, user, templateOwner);
                pdf = await GetSignedPdfFromMinio(id);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not create signed PDF for sharing protocol {Id}", id);
            }
        }

        if (pdf is null)
            return Conflict("The signed PDF for this protocol is not available.");

        var result = await _shareService.CreateAsync(id, user.Id, pdf, HttpContext.RequestAborted);
        switch (result.Status)
        {
            case CreateShareStatus.Created:
                var s = result.Share!;
                return Ok(new CreateShareResponse(s.Id, s.Kennung, s.Code, s.Link, s.ExpiresAt, s.MaxDownloads));
            case CreateShareStatus.TooManyActiveShares:
                return Conflict("There are already too many active shares for this protocol.");
            default:
                return StatusCode(StatusCodes.Status404NotFound, "Sharing is not enabled on this instance.");
        }
    }

    [HttpGet, Authorize, Route("{id}/shares")]
    public async Task<ActionResult<IEnumerable<ShareSummaryResponse>>> ListShares([FromRoute] string id)
    {
        if (_shareService is null || !_shareService.IsEnabled)
            return Ok(Array.Empty<ShareSummaryResponse>());

        var (user, userError) = await GetLoggedInUserOrErrorAsync();
        if (user is null)
            return userError!;

        var (protocol, protocolError) = await LoadProtocolForShareAsync(id);
        if (protocol is null)
            return protocolError!;

        var (hasAccess, _, _) = await CheckProtocolDownloadAccessAsync(protocol, user);
        if (!hasAccess)
            return Forbid();

        var shares = await _shareService.ListActiveAsync(id, HttpContext.RequestAborted);
        return Ok(shares.Select(s => new ShareSummaryResponse(s.Id, s.Kennung, s.CreatedAt, s.ExpiresAt, s.MaxDownloads,
            s.DownloadCount)));
    }

    [HttpDelete, Authorize, Route("{id}/share/{shareId:guid}")]
    public async Task<IActionResult> RevokeShare([FromRoute] string id, [FromRoute] Guid shareId)
    {
        if (_shareService is null || !_shareService.IsEnabled)
            return NotFound();

        var (user, userError) = await GetLoggedInUserOrErrorAsync();
        if (user is null)
            return userError!;

        var (protocol, protocolError) = await LoadProtocolForShareAsync(id);
        if (protocol is null)
            return protocolError!;

        var (hasAccess, _, _) = await CheckProtocolDownloadAccessAsync(protocol, user);
        if (!hasAccess)
            return Forbid();

        var revoked = await _shareService.RevokeAsync(id, shareId, user.Id, HttpContext.RequestAborted);
        return revoked ? NoContent() : NotFound();
    }

    // Every change of a protocol ends its shares, because a share contains the PDF of that time. An error here does
    // not stop the change.
    private async Task RevokeSharesForProtocolAsync(string protocolId, Guid? actorUserId)
    {
        if (_shareService is null)
            return;

        try
        {
            await _shareService.RevokeAllForProtocolAsync(protocolId, actorUserId, HttpContext.RequestAborted);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not revoke shares for protocol {Id}", protocolId);
        }
    }

    private async Task<(UserEntity? User, ActionResult? Error)> GetLoggedInUserOrErrorAsync()
    {
        var result = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (result.IsSuccessful)
            return (result.Value, null);

        ActionResult error = result.Error switch
        {
            ApiContextExtensions.ErrorCodes.NotFound => NotFound("User not found"),
            ApiContextExtensions.ErrorCodes.Unauthorized => NotFound("User not authorized"),
            ApiContextExtensions.ErrorCodes.ClaimMissing or ApiContextExtensions.ErrorCodes.InvalidClaim =>
                Problem("Incorrect IdP-Configuration.", statusCode: 500),
            _ => Problem("Unknown error", statusCode: 500),
        };
        return (null, error);
    }

    private async Task<(ProtocolOwner? Protocol, ActionResult? Error)> LoadProtocolForShareAsync(string id)
    {
        var response = await _osClient.SearchAsync<ProtocolOwner>(descriptor => descriptor
                .Index("protocols")
                .Query(q => q.Term(t => t.Field("_id").Value(id))),
            HttpContext.RequestAborted);

        if (!response.IsValid || response.Hits.Count == 0)
            return (null, NotFound("Protocol not available."));

        var protocol = response.Hits.First().Source;
        protocol.Id = response.Hits.First().Id;
        return (protocol, null);
    }

    // Same rule as for the PDF download: managers of the group or a parent group, or the owner with download rights.
    private async Task<(bool HasAccess, EvaluationAuthorization EvalAuth, HashSet<Guid> GroupGuids)>
        CheckProtocolDownloadAccessAsync(ProtocolOwner protocol, UserEntity user)
    {
        var protocolGroupGuids = protocol.groupID
            .Select(gid => Guid.TryParse(gid, out var parsed) ? parsed : Guid.Empty)
            .Where(gid => gid != Guid.Empty)
            .ToHashSet();

        var evalAuth = await new EvaluationAuthorizationService(_dbContext).BuildForUserAsync(user);

        var manageAuthorized = evalAuth.DirectManageGroups ?? new HashSet<Guid>();
        var manageChildAuthorized = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: _dbContext,
            standardPermissions: new[] { PermissionIdentifiers.ManageChildGroupProtocols },
            observeParentsAndAdd: true,
            copyPermissionToChilds: new[] { PermissionIdentifiers.ManageChildGroupProtocols }
        ).ToHashSet();
        var downloadAuthorized = evalAuth.DirectDownloadableOwnGroups ?? new HashSet<Guid>();
        var isOwner = string.Equals(protocol.userID, user.Id.ToString(), StringComparison.Ordinal);

        var hasAccess = protocolGroupGuids.Any(gid =>
            manageAuthorized.Contains(gid)
            || manageChildAuthorized.Contains(gid)
            || (isOwner && downloadAuthorized.Contains(gid)));

        return (hasAccess, evalAuth, protocolGroupGuids);
    }

    private async Task<TemplateOwner?> ResolveTemplateForProtocolAsync(ProtocolOwner protocol, UserEntity user,
        EvaluationAuthorization evalAuth, HashSet<Guid> protocolGroupGuids)
    {
        var userGroupIds = user.GroupRoles.Select(x => x.Group.Id.ToString()).ToArray();
        var templateOwner = await GetTemplateFromOs(userGroupIds, protocol.ProtocolModel.Id,
            protocol.ProtocolModel.version, HttpContext.RequestAborted);
        if (templateOwner is not null)
            return templateOwner;

        var mayEvaluate =
            await evalAuth.IsAllowedForChildAsync(protocol.ProtocolModel.Id, protocolGroupGuids, HttpContext.RequestAborted)
            || await evalAuth.IsAllowedAsync(protocol.ProtocolModel.Id, protocolGroupGuids, HttpContext.RequestAborted);
        if (!mayEvaluate)
            return null;

        return await GetTemplateFromOsViaId(protocol.ProtocolModel.Id, protocol.ProtocolModel.version,
            HttpContext.RequestAborted);
    }
}
