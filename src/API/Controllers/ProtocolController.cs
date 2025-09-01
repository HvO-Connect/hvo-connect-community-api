using System.Text.Json;
using API.Data;
using API.Queries;
using API.Validator;
using Asp.Versioning;
using HVO.Domain;
using HVO.Domain.Data;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Minio;
using Minio.DataModel.Args;
using OpenSearch.Client;
using OpenSearch.Net;
using QuestPDF.Fluent;

namespace API.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/protocol")]
public class ProtocolController : ControllerBase
{
    private readonly ILogger<ProtocolController> _logger;
    private readonly IOpenSearchClient _osClient;
    private readonly ApplicationDbContext _dbContext;
    private readonly IMinioClient _minioClient;
    private readonly IMediator _mediator;
    private const string BucketName = "templates";

    public ProtocolController(ILogger<ProtocolController> logger, IOpenSearchClient osClient,
        ApplicationDbContext applicationDbContext, IMinioClient minioClient, IMediator mediator)
    {
        _logger = logger;
        _osClient = osClient;
        _dbContext = applicationDbContext;
        _minioClient = minioClient;
        _mediator = mediator;
        EnsureVersionedBucketExists()
            .GetAwaiter()
            .GetResult();
    }

    private async Task EnsureVersionedBucketExists()
    {
        var exists = await _minioClient.BucketExistsAsync(
            new BucketExistsArgs() { IsBucketCreationRequest = false }.WithBucket(BucketName));

        if (!exists)
        {
            var makeBucketArgs = new MakeBucketArgs().WithBucket(BucketName);
            await _minioClient.MakeBucketAsync(makeBucketArgs, HttpContext.RequestAborted);
            var setVersioningArgs = new SetVersioningArgs().WithBucket(BucketName)
                .WithVersioningEnabled();
            await _minioClient.SetVersioningAsync(setVersioningArgs, HttpContext.RequestAborted);
        }
    }
    // POST: v1/protocol for a new protocol from the user Out of OpenSearch

    [HttpPost, Route(""), Authorize]
    public async Task<ActionResult<string>> Post([FromBody] ProtocolModel postProtocolModel)
    {
        if (postProtocolModel.State != ProtocolState.NotApproved)
        {
            return BadRequest("A new protocol can't be approved immediately.");
        }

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
        var userGroups = foundUser.GroupRoles.Select(x => x.Group.Id.ToString()).ToArray();

        var templateOwners = await GetTemplateFromOs(userGroups, postProtocolModel.Id, postProtocolModel.version,
            HttpContext.RequestAborted);
        if (templateOwners is null)
        {
            _logger.LogInformation("No template found for the user");
            return BadRequest("No template found for the user");
        }

        if (!templateOwners.templateModel.ApprovalProcess && postProtocolModel.markAsDraft == false)
        {
            postProtocolModel.State = ProtocolState.Approved;
        }

        if (!ValidateAndSortProtocol.ValidateAndSortProtocolModel(postProtocolModel, templateOwners.templateModel))
        {
            _logger.LogInformation("Protocol is not valid");
            return BadRequest();
        }

        // Check if the user is authorized to post the protocol
        ICollection<string> groupIds = postProtocolModel.groupIds ?? new List<string>();
        if(postProtocolModel.groupIds is { Count: > 0 })
        {
            if (!postProtocolModel.groupIds.All(x => templateOwners.groupID.Contains(x, StringComparer.Ordinal)))
            {
                _logger.LogInformation("User is not authorized to post protocol");
                return Unauthorized("User is not authorized to post protocol");
            }
            groupIds = postProtocolModel.groupIds;
        }
        else
        {
            groupIds = templateOwners.groupID;
        }

        // Update the protocolModel with the new values
        postProtocolModel = ValidateAndSortProtocol.SortProtocolModel(postProtocolModel, templateOwners.templateModel);

        var entity = await _dbContext.UserEntities.Cast<IEntity>()
            .Include(userEntity => userEntity.GroupRoles).ThenInclude(x=> x.Group)
            .FirstOrDefaultAsync(user => user.Id == foundUser.Id, cancellationToken: HttpContext.RequestAborted);

        if (entity is null)
        {
            entity = await _dbContext.GroupEntities.Cast<IEntity>()
                .Include(groupEntity => groupEntity.GroupRoles).ThenInclude(x=> x.Group)
                .FirstOrDefaultAsync(user => user.Id == foundUser.Id, cancellationToken: HttpContext.RequestAborted);
        }

        if (entity is null)
        {
            return NotFound("User not found");
        }

        var requiredGroupIds = groupIds.Select(Guid.Parse).ToHashSet();

        var authorizedGroupIds = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            requiredGroupPermissions: new[] { PermissionIdentifiers.WriteProtocols }
        );

        if (!requiredGroupIds.All(gid => authorizedGroupIds.Contains(gid)))
        {
            return Forbid();
        }

        var protocolOwner = new ProtocolOwner
        {
            ProtocolModel = postProtocolModel, groupID = groupIds, userID = foundUser.Id.ToString(),
        };

        var response =
            await _osClient.IndexAsync(protocolOwner, i => i.Index("protocols"),
                HttpContext.RequestAborted);

        if (response.IsValid)
{
    // If protocol ends up Approved right away (no approval process & not draft), create signed PDF
    if (postProtocolModel.State == ProtocolState.Approved)
    {
        try
        {
            await CreateAndStoreSignedPdf(response.Id, protocolOwner, foundUser);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating/storing signed PDF for {Id}", response.Id);
            // do not fail the request; PDF can be generated later
        }
    }
    return Ok(response.Id);
}

        _logger.LogError("Protocol couldn't be saved");
        return BadRequest(response.ServerError);
    }

    // PUT: v1/protocol for an existing protocol from the user Out of OpenSearch
    [HttpPut, Authorize, Route("{id}")]
    public async Task<IActionResult> Put(string id, [FromBody] ProtocolModel putProtocolModel)
    {
        _logger.LogDebug("Schema initial: {Serialize}", JsonSerializer.Serialize(putProtocolModel.Schema));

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
        var userGroups = foundUser.GroupRoles.Select(x => x.Group.Id.ToString())
            .ToArray();

        var templateOwner = await GetTemplateFromOs(userGroups, putProtocolModel.Id, putProtocolModel.version);
        if (templateOwner is null)
        {
            _logger.LogInformation("No template found for the user");
            return BadRequest();
        }

        if (!ValidateAndSortProtocol.ValidateAndSortProtocolModel(putProtocolModel, templateOwner.templateModel))
        {
            _logger.LogInformation("Protocol is not valid");
            return BadRequest();
        }

        _logger.LogDebug($"Schema Post-Validate: {JsonSerializer.Serialize(putProtocolModel.Schema)}");

        // Check if the user is authorized to post the protocol
        ICollection<string> groupIds = putProtocolModel.groupIds ?? new List<string>();
        if (putProtocolModel.groupIds is { Count: > 0 })
        {
            if (!putProtocolModel.groupIds.All(x => templateOwner.groupID.Contains(x, StringComparer.Ordinal)))
            {
                _logger.LogInformation("User is not authorized to post protocol");
                return Unauthorized("User is not authorized to post protocol");
            }

            groupIds = putProtocolModel.groupIds;
        }
        else
        {
            groupIds = templateOwner.groupID;
        }

        // Update the protocolModel with the new values
        putProtocolModel = ValidateAndSortProtocol.SortProtocolModel(putProtocolModel, templateOwner.templateModel);
        _logger.LogDebug($"Schema Post-Sort: {JsonSerializer.Serialize(putProtocolModel.Schema)}");

        var response = await SearchProtocolOwner(id, foundUser.Id.ToString());
        if (response == null || !response.IsValid)
        {
            return BadRequest();
        }

        if (response.Documents.Count == 0 || response.Documents.Count > 1)
        {
            return NotFound();
        }

    var existingProtocol = response.Hits.First().Source;
    var protocol = response.Hits.First().Source;
    var protocolGroupIds = protocol.groupID.Select(Guid.Parse).ToHashSet();
    var isOwner = protocol.userID == foundUser.Id.ToString();

    // Preserve existing history always; add a new history entry only when not saving as draft
    if (putProtocolModel.markAsDraft != true)
    {
        // Not a draft => record a new history entry for changed elements
        putProtocolModel = CreateHistoryForChangedElements(existingProtocol.ProtocolModel, putProtocolModel, foundUser, addNewEntry: true);
    }
    // Not a draft => record a new history entry for changed elements
    else if(existingProtocol.ProtocolModel.markAsDraft == false && putProtocolModel.markAsDraft == true)
    {
        putProtocolModel = CreateHistoryForChangedElements(existingProtocol.ProtocolModel, putProtocolModel, foundUser, addNewEntry: true);
    }
    else
    {
        // Draft => keep existing history but do not add a new history entry
        putProtocolModel = CreateHistoryForChangedElements(existingProtocol.ProtocolModel, putProtocolModel, foundUser, addNewEntry: false);
    }

        if (isOwner)
        {
            var authorizedGroupIds = GroupAccessHelper.GetAuthorizedGroupIds(
                foundUser,
                standardPermissions: new[] { PermissionIdentifiers.WriteProtocols }
            );

            if (!protocolGroupIds.All(gid => authorizedGroupIds.Contains(gid)))
            {
                return Forbid();
            }
        }
        else
        {
            var authorizedGroupIds = GroupAccessHelper.GetAuthorizedGroupIds(
                foundUser,
                standardPermissions: new[] { PermissionIdentifiers.WriteProtocols },
                requiredGroupPermissions: new[] { PermissionIdentifiers.WriteGroupProtocols }
            );

            if (!protocolGroupIds.All(gid => authorizedGroupIds.Contains(gid)))
            {
                return Forbid();
            }
        }

        // Set ApprovalState to approved if the protocol is not in approval process else set the state to the current state
        if (!templateOwner.templateModel.ApprovalProcess && putProtocolModel.markAsDraft == false)
        {
            putProtocolModel.State = ProtocolState.Approved;
        }
        else
        {
            putProtocolModel.State = response.Hits.First()
                .Source.ProtocolModel.State;
        }

        var putProtocolOwner = new ProtocolOwner
        {
            ProtocolModel = putProtocolModel,
            groupID = groupIds,
            userID = response.Hits.First()
                .Source.userID,
            Id = response.Hits.First()
                .Id
        };
        _logger.LogDebug($"Schema final: {JsonSerializer.Serialize(putProtocolOwner.ProtocolModel.Schema)}");

        var updateResponse = await _osClient.UpdateAsync<ProtocolOwner>(response.Hits.First()
                .Id,
            descriptor => descriptor.Index("protocols")
                .Doc(putProtocolOwner)
                .Refresh(Refresh.True),
            HttpContext.RequestAborted);

        if (!updateResponse.IsValid)
        {
            return BadRequest();
        }

        // If now Approved, generate/store signed PDF
        if (putProtocolModel.State != ProtocolState.Approved)
        {
            return Ok();
        }

        try
        {
            // build a minimal ProtocolOwner for signing context
            await CreateAndStoreSignedPdf(putProtocolOwner.Id, putProtocolOwner, foundUser);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating/storing signed PDF (PUT) for {Id}", response.Hits.First()
                .Id);
            // non-fatal
        }

        return Ok();
    }

    // GET: v1/protocol for all protocols from the user Out of OpenSearch
    [HttpGet, Authorize, Route(""), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ICollection<ProtocolOwner>>> Get(
        [FromQuery] int page = 0)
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

        var readProtocols = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            standardPermissions: new[] { PermissionIdentifiers.ReadProtocols }
        ).Select(id => id.ToString()).ToHashSet();

        var readGroupProtocols = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            standardPermissions: new[] { PermissionIdentifiers.ReadProtocols },
            requiredGroupPermissions: new[] { PermissionIdentifiers.ReadGroupProtocols }
        ).Select(id => id.ToString()).ToHashSet();

        if (!readProtocols.Any() && !readGroupProtocols.Any())
            return Forbid();

        var userIdStr = foundUser.Id.ToString();

        var shouldClauses = new List<Func<QueryContainerDescriptor<ProtocolOwner>, QueryContainer>>();

        if (readProtocols.Any())
        {
            // userID == current user && groupID ∈ readProtocols
            // Drafts sind erlaubt, daher KEIN must_not auf markAsDraft
            shouldClauses.Add(s => s.Bool(b => b
                .Must(
                    m => m.Term(t => t.Field(f => f.userID).Value(userIdStr)),
                    m => m.Terms(t => t.Field(f => f.groupID).Terms(readProtocols))
                )
            ));
        }

        if (readGroupProtocols.Any())
        {
            // userID != current user && groupID ∈ readGroupProtocols
            // Drafts NICHT anzeigen -> must_not markAsDraft:true
            shouldClauses.Add(s => s.Bool(b => b
                .Must(
                    m => m.Terms(t => t.Field(f => f.groupID).Terms(readGroupProtocols))
                )
                .MustNot(
                    mn => mn.Term(t => t.Field(f => f.userID).Value(userIdStr)),
                    mn => mn.Term(t => t.Field(f => f.ProtocolModel.markAsDraft).Value(true))
                )
            ));
        }

        var response = await _osClient.SearchAsync<ProtocolOwner>(d => d
                .Index("protocols")
                .From(page * 10)
                .Size(10)
                .Sort(s => s.Descending(f => f.ProtocolModel.date).Ascending(new Field("_id")))
                .Query(q => q.Bool(b => b
                    .Should(shouldClauses.ToArray())
                    .MinimumShouldMatch(1)
                ))
        , HttpContext.RequestAborted);

        if (!response.IsValid)
        {
            return BadRequest(response.ServerError);
        }

        var protocolOwners = response.Hits
            .Select(x => {
             var p = x.Source;
             p.Id = x.Id;
             return p;
             }).ToList();

        return Ok(protocolOwners);
    }

    [HttpGet, Authorize, Route("{id}")]
    public async Task<ActionResult<ICollection<ProtocolOwner>>> Get([FromRoute] string id)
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

        var response = await _osClient.SearchAsync<ProtocolOwner>(d => d.Index("protocols")
                .Query(q => q.Term(t => t.Field("_id").Value(id))), HttpContext.RequestAborted);

        if (!response.IsValid)
        {
            return BadRequest();
        }

        if (response.Documents.Count == 0)
        {
            return NotFound();
        }

        var protocol = response.Documents.First();
        protocol.Id = response.Hits.First().Id;

        var protocolGroupIds = protocol.groupID
                .Select(gid => Guid.TryParse(gid, out var parsed) ? parsed : Guid.Empty)
                .Where(gid => gid != Guid.Empty)
                .ToHashSet();

        var isOwner = protocol.userID == foundUser.Id.ToString();

        var hasReadProtocols = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            standardPermissions: new[] { PermissionIdentifiers.ReadProtocols }
        ).ToHashSet();

        var hasReadGroupProtocols = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            standardPermissions: new[] { PermissionIdentifiers.ReadProtocols },
            requiredGroupPermissions: new[] { PermissionIdentifiers.ReadGroupProtocols }
        ).ToHashSet();

        var visible = isOwner
                ? protocolGroupIds.Any(gid => hasReadProtocols.Contains(gid))
                : protocolGroupIds.Any(gid => hasReadGroupProtocols.Contains(gid));

        if (!visible)
            {
                return Forbid();
            }

        if (protocol.ProtocolModel.markAsDraft == true && protocol.userID != foundUser.Id.ToString())
        {
            return Forbid();
        }

        return Ok(new[] { protocol });
    }

    [HttpDelete, Authorize, Route("{id}")]
    public async Task<IActionResult> Delete([FromRoute] string id)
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

        var response = await SearchProtocolOwner(id, foundUser.Id.ToString());
        if (response == null || !response.IsValid)
        {
            return BadRequest();
        }

        if (response.Documents.Count == 0)
        {
            return NotFound();
        }

        var doc = response.Documents.FirstOrDefault();
        if (doc == null)
        {
            return BadRequest();
        }

        var isOwner = doc.userID == foundUser.Id.ToString();
        var protocolGroupIds = doc.groupID.Select(Guid.Parse).ToList();
            // user needs to be permitted in ALL groups which are listed in the protocol
        var authorizedGroupIds = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            standardPermissions: new[] { PermissionIdentifiers.WriteProtocols },
            requiredGroupPermissions: isOwner ? null : new[] { PermissionIdentifiers.WriteGroupProtocols }
        ).ToHashSet();

        if (!protocolGroupIds.All(gid => authorizedGroupIds.Contains(gid)))
        {
            return Forbid();
        }

        var deleteResponse =
            await _osClient.DeleteAsync(new DeleteRequest(response.Hits.First()
                    .Index,
                response.Hits.First()
                    .Id), Request.HttpContext.RequestAborted);

        if (deleteResponse?.IsValid == false)
        {
            return BadRequest();
        }

        return Ok();
    }

    [HttpGet, Authorize, Route("pdf/{id}")]
public async Task<ActionResult> GetTempPDF([FromRoute] string id)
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

    var response = await _osClient.SearchAsync<ProtocolOwner>(descriptor => descriptor
                .Index("protocols")
                .Query(q => q.Term(t => t.Field("_id").Value(id))),
            HttpContext.RequestAborted);

    if (!response.IsValid || response.Hits.Count == 0)
    {
        _logger.LogDebug("Response has had no hits");
        return NotFound("Protocol not available.");
    }

    var protocol = response.Hits.First().Source;
    protocol.Id = response.Hits.First().Id;

    // Berechtigungsprüfung
    var protocolGroupIds = protocol.groupID
        .Select(gid => Guid.TryParse(gid, out var parsed) ? parsed : Guid.Empty)
        .Where(gid => gid != Guid.Empty)
        .ToHashSet();

    var authorizedGroupIds = GroupAccessHelper.GetAuthorizedGroupIds(
        foundUser,
        standardPermissions: new[] { PermissionIdentifiers.ManageProtocols }
    ).ToHashSet();

    var hasAccess = protocolGroupIds.Any(gid => authorizedGroupIds.Contains(gid));

    if (!hasAccess)
    {
        return Forbid();
    }

    // Prüfe ob signierte PDF vorhanden ist (nur wenn Status Approved)
    if (protocol.ProtocolModel.State == ProtocolState.Approved)
    {
        var signedPdfBytes = await GetSignedPdfFromMinio(id);
        if (signedPdfBytes != null)
        {
            return File(signedPdfBytes, "application/pdf", $"{protocol.Id}_signed.pdf");
        }
    }

    // Fallback: Normale PDF generieren
    var userGroupIds = foundUser.GroupRoles.Select(x => x.Group.Id.ToString()).ToHashSet(StringComparer.Ordinal);
    var groupNames = foundUser.GroupRoles.Select(gr => gr.Group.Name).ToArray();

    var templateOwner = await GetTemplateFromOs(userGroupIds.ToArray(), protocol.ProtocolModel.Id,
        protocol.ProtocolModel.version, HttpContext.RequestAborted);

    if (templateOwner == null)
    {
        _logger.LogDebug("Template invalid");
        return BadRequest("Template not found or invalid.");
    }

    var fullNameOfUser = $"{foundUser.FirstName} {foundUser.LastName}";

    var protPdf = HVO.Protocol.ProtocolExport.ExportProtocol(templateOwner.templateModel, protocol.ProtocolModel,
            fullNameOfUser, groupNames);

    return File(protPdf.GeneratePdf(), "application/pdf", $"{protocol.Id}.pdf");
}

    [HttpPost, Authorize, Route("{id}/status")]
    public async Task<ActionResult> UpdateApprovalState([FromRoute] string id, [FromBody] ProtocolState newState)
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

        var userGroups = foundUser.GroupRoles.Select(x => x.Group.Id.ToString()).ToArray();

        var response = await SearchProtocolOwner(id, foundUser.Id.ToString());
        if (response == null || !response.IsValid)
        {
            return BadRequest();
        }

        if (response.Documents.Count == 0)
        {
            return NotFound();
        }

        var doc = response.Documents.FirstOrDefault();

        if (doc == null)
        {
            return BadRequest();
        }

        if (doc.ProtocolModel.markAsDraft == true)
        {
            return BadRequest("Protocol can't be in draft.");
        }

        var template = await GetTemplateFromOs(userGroups, doc.ProtocolModel.Id, doc.ProtocolModel.version,
            HttpContext.RequestAborted);

        if (template is { templateModel.ApprovalProcess: false } or null)
        {
            return StatusCode(StatusCodes.Status405MethodNotAllowed);
        }

        var protocolGroupGuids = doc.groupID.Select(Guid.Parse).ToList();

        var manageAuthorized = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            standardPermissions: new[] { PermissionIdentifiers.ManageProtocols }
        ).ToHashSet();

        var allowed = protocolGroupGuids.All(gid => manageAuthorized.Contains(gid));
        //also user with writeGroupProtocols are NOT able to change to status 1, only owner is allowed to
        switch (newState)
        {
            case ProtocolState.NotApproved:
            {
                if (!allowed || doc.ProtocolModel.State != ProtocolState.InApproval)
                {
                    return BadRequest("Cannot reject: not allowed or wrong current state.");
                }

                break;
            }
            case ProtocolState.InApproval:
            {
                    var isOwner = string.Equals(doc.userID, foundUser.Id.ToString(), StringComparison.Ordinal);
                    if (!isOwner)
                        {
                            return Forbid();
                        }

                    if (doc.ProtocolModel.State == ProtocolState.Approved)
                        {
                            return BadRequest();
                        }

                break;
            }
            case ProtocolState.Approved:
            {
                if (!allowed || doc.ProtocolModel.State != ProtocolState.InApproval)
                {
                    return BadRequest("Cannot approve: incorrect state or does not have permission to change.");
                }

                break;
            }
            default:
                return BadRequest();
        }

        doc.ProtocolModel.State = newState;

        var updateResponse = await _osClient.UpdateAsync<ProtocolOwner>(response.Hits.First()
                .Id,
            descriptor => descriptor.Index("protocols")
                .Doc(doc),
            HttpContext.RequestAborted);

        if (!updateResponse.IsValid)
        {
            return BadRequest();
        }

        // On approval, create/store signed PDF
        if (newState != ProtocolState.Approved)
        {
            return Ok();
        }

        try
        {
            var saved = response.Hits.First().Source;
            saved.Id = response.Hits.First().Id;
            await CreateAndStoreSignedPdf(saved.Id, saved, foundUser);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating/storing signed PDF (state change) for {Id}", response.Hits.First().Id);
        }

        return Ok();
    }

    public record CategoryCommentDto(int CategoryIndex, string Text);
    public record UpsertCommentsRequest(IReadOnlyList<CategoryCommentDto> Comments);
    [HttpPost, Authorize, Route("{id}/comments")]
    public async Task<IActionResult> UpsertCategoryComments([FromRoute] string id, [FromBody] UpsertCommentsRequest body)
    {
        var getLoggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!getLoggedInUserResult.IsSuccessful)
        {
            return getLoggedInUserResult.Error switch
            {
                ApiContextExtensions.ErrorCodes.NotFound => NotFound("User not found"),
                ApiContextExtensions.ErrorCodes.Unauthorized => Unauthorized("User not authorized"),
                ApiContextExtensions.ErrorCodes.ClaimMissing or ApiContextExtensions.ErrorCodes.InvalidClaim =>
                    Problem("Incorrect IdP-Configuration.", statusCode: 500),
                _ => Problem("Unknown error", statusCode: 500),
            };
        }
        var user = getLoggedInUserResult.Value;

        var search = await _osClient.SearchAsync<ProtocolOwner>(s => s
            .Index("protocols")
            .Size(1)
            .Query(q => q.Term(t => t.Field("_id").Value(id))),
            HttpContext.RequestAborted);

        if (!search.IsValid) return BadRequest();
        if (search.Documents.Count == 0) return NotFound();

        var hit = search.Hits.First();
        var doc = hit.Source;
        doc.Id = hit.Id;

        // Nur ManageProtocols – owner ohne Manage hat keinen Zugriff
        var protocolGroupGuids = doc.groupID.Select(Guid.Parse).ToHashSet();
        var manageAuthorized = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            standardPermissions: new[] { PermissionIdentifiers.ManageProtocols }
        ).ToHashSet();

        var allowed = protocolGroupGuids.All(gid => manageAuthorized.Contains(gid));
        if (!allowed) return Forbid();

        if (doc.ProtocolModel.markAsDraft == true)
            return BadRequest("Protocol can't be in draft.");

        var schema = doc.ProtocolModel.Schema;
        if (schema == null) return BadRequest("Schema missing.");

        if (body.Comments.Count != schema.Count)
            return BadRequest("Must provide a comment for every category.");

        foreach (var c in body.Comments)
        {
            if (c.CategoryIndex < 0 || c.CategoryIndex >= schema.Count)
                return BadRequest($"Invalid categoryIndex: {c.CategoryIndex}");

            schema[c.CategoryIndex].comment = (c.Text ?? string.Empty).Trim();
        }

        var updateResponse = await _osClient.UpdateAsync<ProtocolOwner>(
            doc.Id,
            u => u.Index("protocols").Doc(doc).Refresh(Refresh.True),
            HttpContext.RequestAborted
        );

        if (!updateResponse.IsValid) return BadRequest();

        return Ok();
    }

    // Get all protocols for user with ApprovalState and markAsDraft
    [HttpGet, Authorize, Route("evaluate")]
    public async Task<ActionResult<ICollection<ProtocolOwner>>> GetProtocolsWithState([FromQuery] ProtocolState state,
        bool? markAsDraft, int page = 0)
    {
        // get all Documents in index protocols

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

        var user = getLoggedInUserResult.Value;

        var authorizedGroupIds = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            standardPermissions: new[] { PermissionIdentifiers.ManageProtocols }
        ).ToHashSet();

        if (!authorizedGroupIds.Any())
        {
            return Forbid();
        }

        var response = await _osClient.SearchAsync<ProtocolOwner>(s => s
                .Index("protocols")
                .From(page * 10)
                .Size(10)
                .Sort(ss => ss.Descending(f => f.ProtocolModel.date).Ascending(new Field("_id")))
                .Query(q => q.Bool(b => b
                    .Filter(
                        f => f.Terms(t => t.Field(f => f.groupID).Terms(authorizedGroupIds)),
                        f => f.Term(t => t.Field(f => f.ProtocolModel.State).Value(state)),
                        f => markAsDraft is null
                            ? f.MatchAll()
                            : f.Term(t => t.Field(f => f.ProtocolModel.markAsDraft).Value(markAsDraft))
                    )
                )),
                HttpContext.RequestAborted);

        if (!response.IsValid)
        {
            return BadRequest(response.ServerError);
        }

        if (response.Documents.Count == 0)
        {
            return NotFound();
        }

        var protocols = response.Hits.Select(hit =>
            {
                var p = hit.Source;
                p.Id = hit.Id;
                return p;
            }).ToList();

            return Ok(protocols);
    }

    // Get all protocols for user with an search query
    [HttpGet, Authorize, Route("search")]
    public async Task<ActionResult<ICollection<ProtocolOwner>>> GetProtocolsWithState(
        [FromQuery] string searchQuery,
        int page = 0)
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

        var user = getLoggedInUserResult.Value;

        var readGroups = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            standardPermissions: new[] { PermissionIdentifiers.ReadProtocols }
        ).ToHashSet();

        var readGroupGroups = GroupAccessHelper.GetAuthorizedGroupIds(
             user,
             standardPermissions: new[] { PermissionIdentifiers.ReadProtocols },
            requiredGroupPermissions: new[] { PermissionIdentifiers.ReadGroupProtocols }
        ).ToHashSet();

        var response = await _mediator.Send(
            new QueryProtocolsBySearchQuery(
                searchQuery,
                user.Id,
                readGroups,
                readGroupGroups,
                page
            ),HttpContext.RequestAborted);

        if (response == null)
        {
            return BadRequest();
        }

        return Ok(response);
    }

    private async Task<ISearchResponse<ProtocolOwner>?> SearchProtocolOwner(string id, string userId)
    {
        var getLoggedInUserResult = await this.HttpContext.GetLoggedInUserAsync(_dbContext);

        if (!getLoggedInUserResult.IsSuccessful)
        {
            return null;
        }

        var foundUser = getLoggedInUserResult.Value;
        var userGroups = foundUser.GroupRoles.Select(x => x.Group.Id.ToString()).ToList();

        var groupIds = foundUser.GroupRoles.Select(x => x.GroupId)
            .ToList();
        groupIds.AddRange(foundUser.OwnedGroups.Select(x => x.Id));
        groupIds = groupIds.Distinct().ToList();

        var response = await _osClient.SearchAsync<ProtocolOwner>(descriptor => descriptor
                .Index("protocols")
                .Query(q => q.Bool(b => b.Should(
                        m => m.Terms(t => t.Field(f => f.groupID)
                            .Terms(groupIds)),
                        m => m.Term(t => t.Field(f => f.userID)
                            .Value(userId))
                    )
                    .Must(m => m.Term(t => t.Field("_id")
                        .Value(id))))
                ), HttpContext.RequestAborted)
            .ConfigureAwait(false);
        return response;
    }

    private async Task<TemplateOwner?> GetTemplateFromOs(string[] userGroups, string id, int requestedVersion,
        CancellationToken cancellationToken = default)
    {
        var templateResponse =
            await TemplateController.SearchTemplateOwner(_osClient, userGroups, id, cancellationToken);
        if (!templateResponse.IsValid)
        {
            _logger.LogError("Response is not valid. Response is {templateResponse.IsValid}", templateResponse.IsValid);
            return null;
        }

        var templateOwners = templateResponse.Hits.Select(x =>
            {
                var to = x.Source;
                to.Id = x.Id;
                return to;
            })
            .FirstOrDefault();

        if (templateOwners == null)
        {
            _logger.LogDebug("Template does not exist");
            return null;
        }

        if (requestedVersion > templateOwners.version)
        {
            _logger.LogDebug("Requested version can not be higher than existing version");
            return null;
        }

        if (templateOwners.version == requestedVersion)
        {
            return templateOwners;
        }

        return await _mediator.Send(new QueryArchivedTemplateBasedOnVersion(BucketName, id, requestedVersion), cancellationToken);
    }

    private async Task CreateAndStoreSignedPdf(string protocolId, ProtocolOwner protocol, UserEntity foundUser)
    {
        var userGroupIds = foundUser.GroupRoles.Select(x => x.Group.Id.ToString()).ToArray();
        var groupNames = foundUser.GroupRoles.Select(gr => gr.Group.Name).ToArray();

        var templateOwner = await GetTemplateFromOs(userGroupIds, protocol.ProtocolModel.Id,
            protocol.ProtocolModel.version, HttpContext.RequestAborted);

        if (templateOwner == null)
        {
            throw new InvalidOperationException("Template nicht gefunden für signierte PDF-Erstellung");
        }

        var fullNameOfUser = $"{foundUser.FirstName} {foundUser.LastName}";
        var tempOutputPath = Path.GetTempFileName() + ".pdf";

        try
        {
            // Signierte PDF erstellen
            var signedPdfBytes = HVO.Protocol.ProtocolSingExport.ExportSignedProtocol(
                templateOwner.templateModel,
                protocol.ProtocolModel,
                fullNameOfUser,
                groupNames,
                tempOutputPath);

            // In Minio speichern
            var objectName = $"signed-protocols/{protocolId}.pdf";
            await using var stream = new MemoryStream(signedPdfBytes);

            var putObjectArgs = new PutObjectArgs()
                .WithBucket(BucketName)
                .WithObject(objectName)
                .WithStreamData(stream)
                .WithObjectSize(signedPdfBytes.Length)
                .WithContentType("application/pdf");

            await _minioClient.PutObjectAsync(putObjectArgs, HttpContext.RequestAborted);

        }
        finally
        {
            if (System.IO.File.Exists(tempOutputPath))
            {
                System.IO.File.Delete(tempOutputPath);
            }
        }
    }

    private async Task<byte[]?> GetSignedPdfFromMinio(string protocolId)
    {
        try
        {
            var objectName = $"signed-protocols/{protocolId}.pdf";
            using var memoryStream = new MemoryStream();

            var getObjectArgs = new GetObjectArgs()
                .WithBucket(BucketName)
                .WithObject(objectName)
                .WithCallbackStream(stream =>
                {
                    // sync copy into our buffer; avoids CopyToAsync and is .NET 9 friendly
                    stream.CopyTo(memoryStream);
                });

            await _minioClient.GetObjectAsync(getObjectArgs, HttpContext.RequestAborted);

            if (memoryStream.Length == 0)
                return null;

            return memoryStream.ToArray();
        }
        catch (Exception ex)
        {
            return null;
        }
    }

    private ProtocolModel CreateHistoryForChangedElements(ProtocolModel existingProtocol, ProtocolModel newProtocol, UserEntity user, bool addNewEntry = true)
    {
        var modifiedBy = $"{user.FirstName} {user.LastName}";
        var modifiedAt = DateTime.UtcNow;

        for (int i = 0; i < existingProtocol.Schema.Count && i < newProtocol.Schema.Count; i++)
        {
            var existingSchema = existingProtocol.Schema[i];
            var newSchema = newProtocol.Schema[i];

            for (int j = 0; j < existingSchema.Elements.Count && j < newSchema.Elements.Count; j++)
            {
                var existingElement = existingSchema.Elements[j];
                var newElement = newSchema.Elements[j];

                // Ensure history list exists on the new element
                newElement.History ??= new List<FilledElementHistory>();

                // Preserve existing history entries from the stored protocol (if any) for ALL elements
                if (existingElement.History != null && existingElement.History.Any())
                {
                    // Copy existing history entries to avoid referencing same objects and avoid duplicates
                    var entriesToCopy = existingElement.History
                        .Where(h => !newElement.History.Any(nh => nh.ModifiedAt == h.ModifiedAt && nh.ModifiedBy == h.ModifiedBy))
                        .Select(h => new FilledElementHistory
                        {
                            Value = h.Value?.ToList() ?? new List<string?>(),
                            DeactivateMandatory = h.DeactivateMandatory,
                            ModifiedAt = h.ModifiedAt,
                            ModifiedBy = h.ModifiedBy
                        })
                        .ToList();

                    if (entriesToCopy.Any())
                    {
                        // Append preserved history entries before any new entries (keeps chronological order)
                        newElement.History.AddRange(entriesToCopy);
                    }
                }

                // If the element changed, optionally add a new history entry
                if (HasElementChanged(existingElement, newElement) && addNewEntry)
                {
                    newElement.History.Add(new FilledElementHistory
                    {
                        Value = existingElement.Value?.ToList() ?? new List<string?>(),
                        DeactivateMandatory = existingElement.DeactivateMandatory,
                        ModifiedAt = modifiedAt,
                        ModifiedBy = modifiedBy
                    });
                }

                newSchema.Elements[j] = newElement;
            }
        }
        return newProtocol;
    }

    private static bool HasElementChanged(FilledElements existing, FilledElements newElement)
    {
        // Compare values
        if (existing.Value?.Count != newElement.Value?.Count)
            return true;

        if (existing.Value == null || newElement.Value == null)
        {
            return existing.Value != null || newElement.Value != null;
        }

        if (existing.Value.Where((t, i) => !string.Equals(t
                ?.Trim(), newElement.Value[i]
                ?.Trim(), StringComparison.OrdinalIgnoreCase)).Any())
        {
            return true;
        }

        // Compare DeactivateMandatory
        return false;
    }
}
