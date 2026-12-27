using System.Text.Json;
using System.Text.RegularExpressions;
using API.Data;
using API.Filters;
using API.Queries;
using API.Validator;
using API.Services;
using API.Services.Sharing;
using API.Services.Branding;
using Asp.Versioning;
using HVO.Domain;
using HVO.Fields;
using HVO.Domain.Data;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Minio;
using Minio.DataModel.Args;
using OpenSearch.Client;
using API.Models;
using OpenSearch.Net;
using IEntity = API.Data.IEntity;
using QuestPDF.Fluent;

namespace API.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/protocol")]
[EncryptedRequest(Required = true)]
public partial class ProtocolController : ControllerBase
{
    private readonly ILogger<ProtocolController> _logger;
    private readonly IOpenSearchClient _osClient;
    private readonly ApplicationDbContext _dbContext;
    private readonly IMinioClient _minioClient;
    private readonly IMediator _mediator;
    private readonly NotificationService? _notificationService;
    private readonly ProtocolShareService? _shareService;
    private readonly string BucketName;

    public ProtocolController(ILogger<ProtocolController> logger, IOpenSearchClient osClient,
        ApplicationDbContext applicationDbContext, IMinioClient minioClient, IMediator mediator,
        IConfiguration? configuration = null, NotificationService? notificationService = null,
        ProtocolShareService? shareService = null)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _osClient = osClient ?? throw new ArgumentNullException(nameof(osClient));
        _dbContext = applicationDbContext ?? throw new ArgumentNullException(nameof(applicationDbContext));
        _minioClient = minioClient ?? throw new ArgumentNullException(nameof(minioClient));
        _mediator = mediator ?? throw new ArgumentNullException(nameof(mediator));
        _notificationService = notificationService;
        _shareService = shareService;
        // Some storage providers only offer one bucket with a fixed name.
        BucketName = configuration?["TemplatesBucketName"] ?? "templates";

        // An error here must not stop the controller.
        try
        {
            EnsureVersionedBucketExists()
                .GetAwaiter()
                .GetResult();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "EnsureVersionedBucketExists failed during controller initialization: {Message}", ex.Message);
            // Not thrown again, so that requests still work during the start.
        }
    }

    // The groups that decide which protocols the user may see.
    private (HashSet<Guid> MemberGroups, HashSet<Guid> ReadProtocols, HashSet<Guid> ReadGroupProtocols, HashSet<Guid> ReadChildGroupProtocols) GetProtocolAccessGroups(UserEntity user)
        => GroupAccessHelper.GetProtocolAccessGroups(user, _dbContext);

    private async Task EnsureVersionedBucketExists(CancellationToken ct = default)
    {
        bool found;
        try
        {
            found = await _minioClient.BucketExistsAsync(new BucketExistsArgs().WithBucket(BucketName), ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "BucketExistsAsync check failed for bucket {Bucket}. Proceeding to attempt create.", BucketName);
            found = false;
        }

        if (!found)
        {
            var makeBucketArgs = new MakeBucketArgs().WithBucket(BucketName);
            await _minioClient.MakeBucketAsync(makeBucketArgs, ct).ConfigureAwait(false);
            var setVersioningArgs = new SetVersioningArgs().WithBucket(BucketName)
                .WithVersioningEnabled();
            await _minioClient.SetVersioningAsync(setVersioningArgs, ct).ConfigureAwait(false);
        }
    }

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

        var requestedGroupIds = (postProtocolModel.groupIds ?? new List<String>())
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (requestedGroupIds.Count == 0)
            return BadRequest("Target groups required");

        var requestedChildGuids = new List<Guid>(requestedGroupIds.Count);
        foreach (var gid in requestedGroupIds)
        {
            if (!Guid.TryParse(gid, out var g))
                return BadRequest($"Invalid groupId: {gid}");
            requestedChildGuids.Add(g);
        }

        var templateOwners = await GetTemplateFromOs(userGroups, postProtocolModel.Id, postProtocolModel.version,
            HttpContext.RequestAborted);
        HashSet<string> directAllowed = templateOwners != null
            ? new HashSet<string>(templateOwners.groupID ?? Enumerable.Empty<string>(), StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
        var allRequestedDirectAllowed = templateOwners != null && requestedGroupIds.All(directAllowed.Contains);

        Dictionary<Guid, HashSet<string>> viewMap = null; // Only needed if a group is not allowed directly.

        if (templateOwners is null || !allRequestedDirectAllowed) // A group can also get the template from its parent group.
        {
            viewMap = await BuildChildViewAllowMapAsync(requestedChildGuids, HttpContext.RequestAborted);

            var allAllowedViaView = requestedChildGuids.All(cid =>
                viewMap.TryGetValue(cid, out var set) && set.Contains(postProtocolModel.Id));

            if (templateOwners is null && !allAllowedViaView)
            {
                _logger.LogInformation("No template found for the user (no direct or view delegation)");
                return BadRequest("No template found for the user");
            }

            if (!allRequestedDirectAllowed && allAllowedViaView)
            {
                // A template of a parent group is loaded by its id.
                templateOwners ??= await GetTemplateFromOsViaId(
                    postProtocolModel.Id, postProtocolModel.version, HttpContext.RequestAborted);

                if (templateOwners is null)
                {
                    _logger.LogInformation("Template not found by id/version");
                    return BadRequest("Template not found");
                }

                directAllowed = new HashSet<string>(templateOwners.groupID ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            }
        }

        if (templateOwners is null)
        {
            _logger.LogInformation("No template found for the user (not via delegation or ownership via group)");
            return BadRequest("No template found for the user");
        }

        if (!templateOwners.templateModel.ApprovalProcess && postProtocolModel.markAsDraft == false)
        {
            postProtocolModel.State = ProtocolState.Approved;
        } else if (templateOwners.templateModel.ApprovalProcess && postProtocolModel.markAsDraft == false)
        {
            postProtocolModel.State = ProtocolState.InApproval;
        }

        if (!ValidateAndSortProtocol.ValidateAndSortProtocolModel(postProtocolModel, templateOwners.templateModel))
        {
            _logger.LogInformation("Protocol is not valid");
            return BadRequest();
        }

        for (int i = 0; i < requestedGroupIds.Count; i++)
        {
            var groupId = requestedGroupIds[i];
            var isDirect = directAllowed.Contains(groupId);
            var isViaView = false;

            if (!isDirect)
            {
                var cid = requestedChildGuids[i];
                isViaView = viewMap != null
                            && viewMap.TryGetValue(cid, out var set)
                            && set.Contains(postProtocolModel.Id);
            }

            if (!(isDirect || isViaView))
            {
                _logger.LogInformation("Template not allowed for target group {GroupId}", groupId);
                return Unauthorized("Template not allowed for target group");
            }
        }

        var vehicleCheck = await ValidateVehicleTripReferencesAsync(postProtocolModel, templateOwners.templateModel, requestedGroupIds, HttpContext.RequestAborted);
        if (vehicleCheck != null) return vehicleCheck;

        postProtocolModel = ValidateAndSortProtocol.SortProtocolModel(postProtocolModel, templateOwners.templateModel);
        RemoveHistory(postProtocolModel);
        var groupIds = requestedGroupIds;

        var entity = await _dbContext.UserEntities.Cast<IEntity>()
            .Include(userEntity => userEntity.GroupRoles).ThenInclude(x => x.Group)
            .FirstOrDefaultAsync(user => user.Id == foundUser.Id, cancellationToken: HttpContext.RequestAborted);

        if (entity is null)
        {
            entity = await _dbContext.GroupEntities.Cast<IEntity>()
                .Include(groupEntity => groupEntity.GroupRoles).ThenInclude(x => x.Group)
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

        if (!requiredGroupIds.All(authorizedGroupIds.Contains))
        {
            return Forbid();
        }

        var protocolOwner = new ProtocolOwner
        {
            ProtocolModel = postProtocolModel,
            groupID = groupIds,
            userID = foundUser.Id.ToString(),
        };

        // The app sends its own id for a new protocol, which becomes the id of the document.
        // Sending the same protocol twice then leads to a conflict instead of a duplicate.
        var useClientId = Guid.TryParse(postProtocolModel.ClientProtocolId, out var parsedClientId);
        var clientId = useClientId ? parsedClientId.ToString() : null;

        var response = useClientId
            ? await _osClient.IndexAsync(protocolOwner,
                i => i.Index("protocols").Id(clientId).OpType(OpType.Create),
                HttpContext.RequestAborted)
            : await _osClient.IndexAsync(protocolOwner, i => i.Index("protocols"),
                HttpContext.RequestAborted);

        if (!response.IsValid && useClientId && response.ApiCall?.HttpStatusCode == 409)
        {
            // Sent twice: return the existing protocol if it belongs to the same user.
            var existing = await _osClient.GetAsync<ProtocolOwner>(clientId,
                g => g.Index("protocols"), HttpContext.RequestAborted);

            if (existing.IsValid && existing.Found &&
                string.Equals(existing.Source.userID, foundUser.Id.ToString(), StringComparison.Ordinal))
            {
                _logger.LogInformation("Repeated POST for clientProtocolId {ClientId}, the existing document is returned.", clientId);
                return Ok(clientId);
            }

            _logger.LogWarning("clientProtocolId {ClientId} is already used by a document of another user.", clientId);
            return Conflict("A protocol with this id already exists.");
        }

        if (response.IsValid)
        {
            protocolOwner.Id = response.Id;

            // Approved right away, because the group has no approval process.
            if (postProtocolModel.State == ProtocolState.Approved)
            {
                try
                {
                    try
                    {
                        await WriteOdometerEndValuesAsync(protocolOwner, templateOwners);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to write odometer end values after POST for {Id}", response.Id);
                    }
                    try
                    {
                        await WriteVehicleTripEntriesAsync(protocolOwner, templateOwners);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to write vehicle trip entries after POST for {Id}", response.Id);
                    }
                    await CreateAndStoreSignedPdf(response.Id, protocolOwner, foundUser, templateOwners);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error creating/storing signed PDF for {Id}", response.Id);
                    // The PDF can also be created later.
                }
            }
            return Ok(response.Id);
        }

        _logger.LogError("Protocol couldn't be saved");
        _logger.LogError("OpenSearch request failed: {ErrorType}", response.ServerError?.Error?.Type);
        return BadRequest();
    }

    [HttpPut, Authorize, Route("{id}")]
    public async Task<IActionResult> Put(string id, [FromBody] ProtocolModel putProtocolModel)
    {
        LogSensitiveSchema("initial", putProtocolModel.Schema);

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

        var protocolOwner = await SearchProtocolOwner(id, foundUser.Id.ToString());
        if (protocolOwner == null || !protocolOwner.IsValid) return BadRequest();
        if (protocolOwner.Documents.Count != 1) return NotFound();

        var existingOwner = protocolOwner.Hits.First().Source;
        var existingGroupIds = existingOwner.groupID?
            .Distinct(StringComparer.Ordinal)
            .ToList() ?? new List<string>();

        if (putProtocolModel.groupIds is { Count: > 0 })
        {
            var payloadGroupIds = putProtocolModel.groupIds.Distinct(StringComparer.Ordinal).ToList();
            var same = payloadGroupIds.Count == existingGroupIds.Count
                    && payloadGroupIds.All(g => existingGroupIds.Contains(g, StringComparer.Ordinal));
            if (!same)
                return BadRequest("Changing target groups on update is not allowed.");
        }

        putProtocolModel.groupIds = existingGroupIds;
        var groupIds = existingGroupIds;

        var templateOwner = await GetTemplateFromOs(userGroups, putProtocolModel.Id, putProtocolModel.version);

        if (templateOwner is null)
        {
            var childGuids = groupIds
                .Select(gid => Guid.TryParse(gid, out var parsed) ? parsed : Guid.Empty)
                .Where(g => g != Guid.Empty)
                .ToArray();

            var viewMap = await BuildChildViewAllowMapAsync(childGuids, HttpContext.RequestAborted);

            var allAllowedViaView = childGuids.All(cid => viewMap.TryGetValue(cid, out var set)
                && set.Contains(putProtocolModel.Id));

            if (!allAllowedViaView)
                return Forbid("Template is not visible for all protocol groups (AllowedToView).");

            templateOwner = await GetTemplateFromOsViaId(
                putProtocolModel.Id, putProtocolModel.version, HttpContext.RequestAborted);

            if (templateOwner is null)
                return BadRequest("Template not found.");
        }

        if (!ValidateAndSortProtocol.ValidateAndSortProtocolModel(putProtocolModel, templateOwner.templateModel))
        {
            _logger.LogInformation("Protocol is not valid");
            return BadRequest();
        }

        var vehicleCheck = await ValidateVehicleTripReferencesAsync(putProtocolModel, templateOwner.templateModel, groupIds, HttpContext.RequestAborted);
        if (vehicleCheck != null) return vehicleCheck;

        LogSensitiveSchema("validated", putProtocolModel.Schema);

        putProtocolModel = ValidateAndSortProtocol.SortProtocolModel(putProtocolModel, templateOwner.templateModel);
        RemoveHistory(putProtocolModel);
        LogSensitiveSchema("sorted", putProtocolModel.Schema);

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
        var isOwner = string.Equals(protocol.userID, foundUser.Id.ToString(), StringComparison.Ordinal);

        var authorizedGroupIds = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            standardPermissions: new[] { PermissionIdentifiers.WriteProtocols },
            requiredGroupPermissions: isOwner ? null : new[] { PermissionIdentifiers.WriteGroupProtocols },
            observeParentsAndAdd: !isOwner,
            copyPermissionToChilds: !isOwner ? new[] { PermissionIdentifiers.WriteGroupProtocols } : null
        ).ToHashSet();

        if (!protocolGroupIds.All(authorizedGroupIds.Contains))
            return Forbid();

        if (putProtocolModel.markAsDraft != true)
        {
            putProtocolModel = CreateHistoryForChangedElements(existingProtocol.ProtocolModel, putProtocolModel, foundUser, addNewEntry: true);
        }
        else if (existingProtocol.ProtocolModel.markAsDraft == false && putProtocolModel.markAsDraft == true)
        {
            putProtocolModel = CreateHistoryForChangedElements(existingProtocol.ProtocolModel, putProtocolModel, foundUser, addNewEntry: true);
        }
        else
        {
            putProtocolModel = CreateHistoryForChangedElements(existingProtocol.ProtocolModel, putProtocolModel, foundUser, addNewEntry: false);
        }

        // The server sets the state, so a client can't approve its own protocol.
        if (putProtocolModel.markAsDraft != false)
        {
            putProtocolModel.State = ProtocolState.NotApproved;
        } else if (templateOwner.templateModel.ApprovalProcess)
        {
            putProtocolModel.State = ProtocolState.InApproval;
        } else
        {
            putProtocolModel.State = ProtocolState.Approved;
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
        LogSensitiveSchema("final", putProtocolOwner.ProtocolModel.Schema);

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

        // A share contains the PDF of that time, so every change ends the shares.
        await RevokeSharesForProtocolAsync(putProtocolOwner.Id, foundUser.Id);

        // An approved protocol needs a signed PDF.
        if (putProtocolModel.State != ProtocolState.Approved)
        {
            return Ok();
        }

        try
        {
            try
            {
                await WriteOdometerEndValuesAsync(putProtocolOwner, templateOwner);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to write odometer end values after PUT for {Id}", putProtocolOwner.Id);
            }
            try
            {
                await WriteVehicleTripEntriesAsync(putProtocolOwner, templateOwner);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to write vehicle trip entries after PUT for {Id}", putProtocolOwner.Id);
            }
            await CreateAndStoreSignedPdf(putProtocolOwner.Id, putProtocolOwner, foundUser, templateOwner);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating/storing signed PDF (PUT) for {Id}", response.Hits.First()
                .Id);
            // The PDF can also be created later.
        }

        return Ok();
    }

    [HttpGet, Authorize, Route(""), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ICollection<ProtocolOwner>>> Get(
        [FromQuery] int page = 0,
        [FromQuery] DateTime? dateFrom = null,
        [FromQuery] DateTime? dateTo = null,
        [FromQuery] ProtocolState? state = null,
        [FromQuery] Guid? groupId = null,
        [FromQuery] string? templateId = null)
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
        var (memberGroups, readProtocols, readGroupProtocols, readChildGroupProtocols) = GetProtocolAccessGroups(foundUser);

        if (!readProtocols.Any() && !readGroupProtocols.Any() && !readChildGroupProtocols.Any() && !memberGroups.Any())
            return Forbid();

        var userIdStr = foundUser.Id.ToString();

        var shouldClauses = new List<Func<QueryContainerDescriptor<ProtocolOwner>, QueryContainer>>();

        if (readProtocols.Any())
        {
            // Own protocols in groups with ReadProtocols, also drafts.
            shouldClauses.Add(s => s.Bool(b => b
                .Must(
                    m => m.Term(t => t.Field(f => f.userID).Value(userIdStr)),
                    m => m.Terms(t => t.Field(f => f.groupID).Terms(readProtocols.Select(g => g.ToString()).ToArray()))
                )
            ));
        }

        // Own protocols in the other groups, only drafts and rejected ones.
        if (memberGroups.Any())
        {
            shouldClauses.Add(s => s.Bool(b => b
                .Must(
                    m => m.Term(t => t.Field(f => f.userID).Value(userIdStr)),
                    m => m.Terms(t => t.Field(f => f.groupID).Terms(memberGroups.Select(g => g.ToString()).ToArray())),
                    m => m.Bool(bb => bb
                        .Should(
                            sh => sh.Term(t => t.Field(f => f.ProtocolModel.markAsDraft).Value(true)),
                            sh => sh.Term(t => t.Field(f => f.ProtocolModel.State).Value(ProtocolState.NotApproved))
                        )
                        .MinimumShouldMatch(1)
                    )
                )
            ));
        }

        if (readGroupProtocols.Any())
        {
            // Protocols of others in groups with ReadGroupProtocols, no drafts.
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

        if (readChildGroupProtocols.Any())
        {
            // Protocols of others in subgroups, no drafts.
            shouldClauses.Add(s => s.Bool(b => b
                .Must(
                    m => m.Terms(t => t.Field(f => f.groupID).Terms(readChildGroupProtocols.Select(g => g.ToString()).ToArray()))
                )
                .MustNot(
                    mn => mn.Term(t => t.Field(f => f.userID).Value(userIdStr)),
                    mn => mn.Term(t => t.Field(f => f.ProtocolModel.markAsDraft).Value(true))
                )
            ));
        }

        // Filters of the user. They only narrow the allowed protocols, so a group without access returns nothing.
        var filterClauses = new List<Func<QueryContainerDescriptor<ProtocolOwner>, QueryContainer>>();

        if (state.HasValue)
        {
            var st = state.Value;
            filterClauses.Add(f => f.Term(t => t.Field(p => p.ProtocolModel.State).Value(st)));
        }

        if (dateFrom.HasValue || dateTo.HasValue)
        {
            var (from, toExclusive) = LocalDateTimeParser.ToDayRange(dateFrom, dateTo);
            filterClauses.Add(f => f.DateRange(r =>
            {
                r.Field(p => p.ProtocolModel.date);
                if (from.HasValue) r.GreaterThanOrEquals(from.Value);
                if (toExclusive.HasValue) r.LessThan(toExclusive.Value);
                return r;
            }));
        }

        if (groupId.HasValue)
        {
            var gid = groupId.Value.ToString();
            filterClauses.Add(f => f.Term(t => t.Field(p => p.groupID).Value(gid)));
        }

        if (!string.IsNullOrWhiteSpace(templateId))
        {
            filterClauses.Add(f => f.Term(t => t.Field(p => p.ProtocolModel.Id).Value(templateId)));
        }

        var response = await _osClient.SearchAsync<ProtocolOwner>(d => d
                .Index("protocols")
                .From(page * 10)
                .Size(10)
                .Sort(s => s.Descending(f => f.ProtocolModel.date).Ascending(new Field("_id")))
                .Query(q => q.Bool(b => b
                    .Filter(filterClauses.ToArray())
                    .Should(shouldClauses.ToArray())
                    .MinimumShouldMatch(1)
                ))
        , HttpContext.RequestAborted);

        if (!response.IsValid)
        {
            _logger.LogError("OpenSearch request failed: {ErrorType}", response.ServerError?.Error?.Type);
            return BadRequest();
        }

        var protocolOwners = response.Hits
            .Select(x =>
            {
                var p = x.Source;
                p.Id = x.Id;
                return p;
            }).ToList();

        return Ok(protocolOwners);
    }

    [HttpGet, Authorize, Route("{id}"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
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

        var (memberGroups, readProtocols, readGroupProtocols, readChildGroupProtocols) = GetProtocolAccessGroups(foundUser);

        var visible = false;
        if (isOwner)
        {
            if (protocolGroupIds.Any(gid => readProtocols.Contains(gid)))
            {
                visible = true;
            }
            else if (protocolGroupIds.Any(gid => memberGroups.Contains(gid)))
            {
                // Owners without ReadProtocols only see drafts and rejected protocols.
                visible = protocol.ProtocolModel.markAsDraft == true ||
                          protocol.ProtocolModel.State == ProtocolState.NotApproved;
            }
        }
        else
        {
            // Others need the right to read the group. Drafts are removed later.
            visible = protocolGroupIds.Any(gid => readGroupProtocols.Contains(gid) || readChildGroupProtocols.Contains(gid));
        }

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

        var isOwner = string.Equals(doc.userID, foundUser.Id.ToString(), StringComparison.Ordinal);
        var protocolGroupIds = doc.groupID.Select(Guid.Parse).ToList();
        // The user needs access to all groups of the protocol.
        var authorizedGroupIds = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            standardPermissions: new[] { PermissionIdentifiers.WriteProtocols },
            requiredGroupPermissions: isOwner ? null : new[] { PermissionIdentifiers.WriteGroupProtocols },
            observeParentsAndAdd: !isOwner,
            copyPermissionToChilds: !isOwner ? new[] { PermissionIdentifiers.WriteGroupProtocols } : null
        ).ToHashSet();

        if (!protocolGroupIds.All(authorizedGroupIds.Contains))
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

        await RevokeSharesForProtocolAsync(id, foundUser.Id);

        return Ok();
    }

    [HttpGet, Authorize, Route("pdf/{id}"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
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

        var (hasAccess, evalAuth, protocolGroupGuids) = await CheckProtocolDownloadAccessAsync(protocol, foundUser);

        if (!hasAccess)
        {
            return Forbid();
        }

        // Approved protocols have a signed PDF.
        if (protocol.ProtocolModel.State == ProtocolState.Approved)
        {
            var signedPdfBytes = await GetSignedPdfFromMinio(id);
            if (signedPdfBytes != null)
            {
                return File(signedPdfBytes, "application/pdf", $"{protocol.Id}_signed.pdf");
            }
            _logger.LogWarning("Signed PDF for approved protocol {Id} not found", id);
        }

        var userGroupIds = foundUser.GroupRoles.Select(x => x.Group.Id.ToString()).ToHashSet(StringComparer.Ordinal);

        var templateOwner = await GetTemplateFromOs(userGroupIds.ToArray(), protocol.ProtocolModel.Id,
            protocol.ProtocolModel.version, HttpContext.RequestAborted);

        if (templateOwner == null)
        {
            // Allowed through the group itself or through a parent group.
            var mayEvaluate = await evalAuth.IsAllowedForChildAsync(protocol.ProtocolModel.Id, protocolGroupGuids, HttpContext.RequestAborted)
                            || await evalAuth.IsAllowedAsync(protocol.ProtocolModel.Id, protocolGroupGuids, HttpContext.RequestAborted);

            if (!mayEvaluate)
                return BadRequest("Template not found or not visible.");

            // Then the template is loaded even if it belongs to another group.
            templateOwner = await GetTemplateFromOsViaId(protocol.ProtocolModel.Id, protocol.ProtocolModel.version, HttpContext.RequestAborted);
        }

        if (templateOwner == null)
        {
            _logger.LogDebug("Template invalid");
            return BadRequest("Template not found or invalid.");
        }

        var listOfGroupsOutOffProtokoll = protocol.groupID.Select(Guid.Parse).ToList();
        var groupNames = await _dbContext.Groups
            .Where(g => listOfGroupsOutOffProtokoll.Contains(g.Id))
            .Select(g => g.Name)
            .ToArrayAsync(HttpContext.RequestAborted);

        var fullNameOfUser = protocol.userID;
        if (Guid.TryParse(protocol.userID, out var userId))
        {
            var protocolUser = await _dbContext.UserEntities
                .Where(u => u.Id == userId)
                .Select(u => new { u.FirstName, u.LastName })
                .FirstOrDefaultAsync(HttpContext.RequestAborted);

            if (protocolUser != null)
            {
                var firstName = protocolUser.FirstName ?? string.Empty;
                var lastName = protocolUser.LastName ?? string.Empty;
                fullNameOfUser = $"{firstName} {lastName}".Trim();
            }
            else
            {
                _logger.LogDebug("User not found in database for PDF generation");
                return BadRequest("User not found in database.");
            }
        }
        else
        {
            _logger.LogDebug("UserID in protocol is not a valid GUID");
            return BadRequest("UserID in protocol is not a valid GUID.");
        }

        var logo = await _dbContext.GetPdfLogoAsync(HttpContext.RequestAborted);
        var protPdf = HVO.Protocol.ProtocolExport.ExportProtocol(templateOwner.templateModel, protocol.ProtocolModel,
                fullNameOfUser, groupNames, logo);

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

        var protocolGroupGuids = doc.groupID.Select(Guid.Parse).ToList();

        var evalService = new EvaluationAuthorizationService(_dbContext);
        var evalAuth = await evalService.BuildForUserAsync(foundUser);
        var allowedParent = await evalAuth.IsAllowedAsync(
            doc.ProtocolModel.Id,
            protocolGroupGuids,
            HttpContext.RequestAborted);

        var allowedChild = await evalAuth.IsAllowedForChildAsync(
            doc.ProtocolModel.Id,
            protocolGroupGuids,
            HttpContext.RequestAborted);

        if (!allowedParent && !allowedChild)
        {
            return BadRequest("User is not allowed to change the status for this protocol.");
        }

        var template = await GetTemplateFromOs(userGroups, doc.ProtocolModel.Id, doc.ProtocolModel.version, HttpContext.RequestAborted)
            ?? await GetTemplateFromOsViaId(doc.ProtocolModel.Id, doc.ProtocolModel.version, HttpContext.RequestAborted);

        if (template is { templateModel.ApprovalProcess: false } or null)
        {
            return StatusCode(StatusCodes.Status405MethodNotAllowed);
        }

        // Only the owner may set status 1, not users with WriteGroupProtocols.
        switch (newState)
        {
            case ProtocolState.NotApproved:
                {
                    if (doc.ProtocolModel.State != ProtocolState.InApproval)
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
                    if (doc.ProtocolModel.State != ProtocolState.InApproval)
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

        await RevokeSharesForProtocolAsync(response.Hits.First().Id, foundUser.Id);

        if (newState == ProtocolState.NotApproved)
        {
            try
            {
                if (_notificationService != null)
                {
                    await _notificationService.NotifyProtocolStateChangeAsync(doc, ProtocolState.NotApproved, HttpContext.RequestAborted);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send notification for rejected protocol {Id}", response.Hits.First().Id);
            }
        }

        if (newState != ProtocolState.Approved)
        {
            return Ok();
        }

        // The notification is sent before the PDF is created.
        try
        {
            if (_notificationService != null)
            {
                await _notificationService.NotifyProtocolStateChangeAsync(doc, ProtocolState.Approved, HttpContext.RequestAborted);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send notification for approved protocol {Id}", response.Hits.First().Id);
        }

        try
        {
            var saved = response.Hits.First().Source;
            saved.Id = response.Hits.First().Id;
            try
            {
                await WriteOdometerEndValuesAsync(saved, template);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to write odometer end values after approval for {Id}", response.Hits.First().Id);
            }
            try
            {
                await WriteVehicleTripEntriesAsync(saved, template);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to write vehicle trip entries after approval for {Id}", response.Hits.First().Id);
            }
            await CreateAndStoreSignedPdf(saved.Id, saved, foundUser, template);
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

        if (!search.IsValid)
            return BadRequest();
        if (search.Documents.Count == 0)
            return NotFound();

        var hit = search.Hits.First();
        var doc = hit.Source;
        doc.Id = hit.Id;

        // Needs ManageProtocols. The owner alone has no access.
        var protocolGroupGuids = doc.groupID.Select(Guid.Parse).ToHashSet();
        var evalService = new EvaluationAuthorizationService(_dbContext);
        var evalAuth = await evalService.BuildForUserAsync(user);
        var mayEvaluateParent = await evalAuth.IsAllowedAsync(
            doc.ProtocolModel.Id,
            protocolGroupGuids,
            HttpContext.RequestAborted);
        var mayEvaluateChild = await evalAuth.IsAllowedForChildAsync(
            doc.ProtocolModel.Id,
            protocolGroupGuids,
            HttpContext.RequestAborted);

        if (!mayEvaluateParent && !mayEvaluateChild)
            return Forbid();

        if (doc.ProtocolModel.markAsDraft == true)
            return BadRequest("Protocol can't be in draft.");

        var schema = doc.ProtocolModel.Schema;
        if (schema == null)
            return BadRequest("Schema missing.");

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

        if (!updateResponse.IsValid)
            return BadRequest();

        return Ok();
    }

    [HttpGet, Authorize, Route("evaluate"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ICollection<ProtocolOwner>>> GetEvaluationProtocolsWithState(
        [FromQuery] ProtocolState state, CancellationToken ct, bool? markAsDraft, int page = 0)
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

        var evalService = new EvaluationAuthorizationService(_dbContext);
        var evalAuth = await evalService.BuildForUserAsync(user);

        var directManageGroups = evalAuth.DirectManageGroups ?? new HashSet<Guid>();
        var parentsWithChildAccess = evalAuth.ParentsWithChildAccess ?? new HashSet<Guid>();
        if (!directManageGroups.Any() && !parentsWithChildAccess.Any())
            return Forbid();

        var shouldClauses = await EvaluationProtocolQuery.BuildShouldClausesAsync(_osClient, _dbContext, evalAuth, ct);

        var response = await _osClient.SearchAsync<ProtocolOwner>(s => s
            .Index("protocols")
            .From(page * 10)
            .Size(10)
            .Sort(ss => ss.Descending(f => f.ProtocolModel.date).Ascending(new Field("_id")))
                .Query(q => q.Bool(b => b
                    .Filter(
                        f => f.Term(t => t.Field(p => p.ProtocolModel.State).Value(state)),
                        f => markAsDraft is null
                            ? f.MatchAll()
                            : f.Term(t => t.Field(p => p.ProtocolModel.markAsDraft).Value(markAsDraft))
                    )
                    .Should(shouldClauses.ToArray())
                    .MinimumShouldMatch(1)
                )), HttpContext.RequestAborted);

        if (!response.IsValid)
        {
            _logger.LogError("OpenSearch request failed: {ErrorType}", response.ServerError?.Error?.Type);
            return BadRequest();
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

    [HttpGet, Authorize, Route("search"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ICollection<ProtocolOwner>>> SearchProtocols(
        [FromQuery] string searchQuery,
        [FromQuery] int page = 0,
        [FromQuery] DateTime? dateFrom = null,
        [FromQuery] DateTime? dateTo = null,
        [FromQuery] ProtocolState? state = null,
        [FromQuery] Guid? groupId = null,
        [FromQuery] string? templateId = null)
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

        var (memberGroups, readProtocols, readGroupProtocols, readChildGroupProtocols) = GetProtocolAccessGroups(user);

        var response = await _mediator.Send(
            new QueryProtocolsBySearchQuery(
                searchQuery,
                user.Id,
                readProtocols,
                readGroupProtocols,
                readChildGroupProtocols,
                memberGroups,
                dateFrom,
                dateTo,
                state,
                groupId,
                templateId,
                page
            ), HttpContext.RequestAborted);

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
        _logger.LogDebug("GetTemplateFromOs");
        _logger.LogDebug("UserGroups: {userGroups}", string.Join(", ", userGroups));
        _logger.LogDebug("ID: {id}", id);
        var templateResponse =
            await TemplateController.SearchTemplateOwner(_osClient, userGroups, id, cancellationToken);
        if (!templateResponse.IsValid)
        {
            _logger.LogError("Template search failed for {Id}", id);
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

        _logger.LogDebug("Attempt to find version {Version} for document {Id}", requestedVersion, id);

        return await _mediator.Send(new QueryArchivedTemplateBasedOnVersion(BucketName, id, requestedVersion), cancellationToken);
    }

    private async Task<TemplateOwner?> GetTemplateFromOsViaId(
    string id,
    int requestedVersion,
    CancellationToken ct = default)
    {
        _logger.LogDebug("GetTemplate via ID -> Id:{id}, Ver:{ver}", id, requestedVersion);

        var resp = await _osClient.SearchAsync<TemplateOwner>(s => s
            .Index("templates")
            .Size(1)
            .Query(q => q.Ids(i => i.Values(id))), ct);

        if (!resp.IsValid || resp.Hits.Count == 0)
            return null;

        var latest = resp.Hits.First();
        var owner = latest.Source;
        owner.Id = latest.Id;

        if (requestedVersion > owner.version)
            return null;

        if (requestedVersion == owner.version)
            return owner;

        _logger.LogDebug("Loaded version {req} for template {id}", requestedVersion, id);
        return await _mediator.Send(
            new QueryArchivedTemplateBasedOnVersion(BucketName, id, requestedVersion), ct);
    }

    private async Task CreateAndStoreSignedPdf(string protocolId, ProtocolOwner protocol, UserEntity foundUser, TemplateOwner? providedTemplateOwner = null)
    {
        var userGroupIds = foundUser.GroupRoles.Select(x => x.Group.Id.ToString()).ToArray();

        TemplateOwner? templateOwner = providedTemplateOwner;
        if (templateOwner == null)
        {
            templateOwner = await GetTemplateFromOs(userGroupIds, protocol.ProtocolModel.Id,
                protocol.ProtocolModel.version, HttpContext.RequestAborted);
        }

        if (templateOwner == null)
        {
            throw new InvalidOperationException("Template nicht gefunden für signierte PDF-Erstellung");
        }

        var listOfGroupsOutOffProtokoll = protocol.groupID.Select(Guid.Parse).ToList();
        var groupNames = await _dbContext.Groups
            .Where(g => listOfGroupsOutOffProtokoll.Contains(g.Id))
            .Select(g => g.Name)
            .ToArrayAsync(HttpContext.RequestAborted);

        var fullNameOfUser = protocol.userID;
        if (Guid.TryParse(protocol.userID, out var userId))
        {
            var protocolUser = await _dbContext.UserEntities
                .Where(u => u.Id == userId)
                .Select(u => new { u.FirstName, u.LastName })
                .FirstOrDefaultAsync(HttpContext.RequestAborted);

            if (protocolUser != null)
            {
                var firstName = protocolUser.FirstName ?? string.Empty;
                var lastName = protocolUser.LastName ?? string.Empty;
                fullNameOfUser = $"{firstName} {lastName}".Trim();
            }
            else
            {
                _logger.LogDebug("User not found in database for PDF generation");
                throw new InvalidOperationException("User not found in database for PDF generation");
            }
        }
        else
        {
            _logger.LogDebug("UserID in protocol is not a valid GUID");
            throw new InvalidOperationException("UserID in protocol is not a valid GUID");
        }

        var logo = await _dbContext.GetPdfLogoAsync(HttpContext.RequestAborted);
        var tempOutputPath = Path.GetTempFileName() + ".pdf";

        try
        {
            var signedPdfBytes = HVO.Protocol.ProtocolSingExport.ExportSignedProtocol(
                templateOwner.templateModel,
                protocol.ProtocolModel,
                fullNameOfUser,
                groupNames,
                tempOutputPath,
                logo);

            var objectName = $"signed-protocols/{protocolId}.pdf";
            await using var stream = new MemoryStream(signedPdfBytes);

            var putObjectArgs = new PutObjectArgs()
                .WithBucket(BucketName)
                .WithObject(objectName)
                .WithStreamData(stream)
                .WithObjectSize(signedPdfBytes.Length)
                .WithContentType("application/pdf");

            await _minioClient.PutObjectAsync(putObjectArgs, HttpContext.RequestAborted);

            _logger.LogInformation("Signed PDF for protocol {Id} stored in MinIO", protocolId);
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
                    // Copied synchronously, see StartSystemExportCommandHandler.
                    stream.CopyTo(memoryStream);
                });

            await _minioClient.GetObjectAsync(getObjectArgs, HttpContext.RequestAborted);

            if (memoryStream.Length == 0)
                return null;

            return memoryStream.ToArray();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Signed PDF for protocol {Id} not found in MinIO", protocolId);
            return null;
        }
    }

    private void LogSensitiveSchema(string step, object schema)
    {
        if (SensitiveLogging.Enabled)
        {
            _logger.LogDebug("Protocol schema ({Step}): {Schema}", step, JsonSerializer.Serialize(schema));
        }
    }

    // Removes the history sent by a client. Only the server writes the history, so nobody can fake entries.
    private static void RemoveHistory(ProtocolModel protocol)
    {
        foreach (var element in protocol.Schema.SelectMany(schema => schema.Elements))
        {
            element.History = null;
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

                newElement.History ??= new List<FilledElementHistory>();

                // Keeps the history of every field.
                if (existingElement.History != null && existingElement.History.Any())
                {
                    var entriesToCopy = existingElement.History
                        .Select(h => new FilledElementHistory
                        {
                            Value = h.Value?.ToList() ?? new List<string?>(),
                            DeactivateMandatory = h.DeactivateMandatory,
                            MandatoryDeactivatedByRuleset = h.MandatoryDeactivatedByRuleset,
                            HiddenByRuleset = h.HiddenByRuleset,
                            ModifiedAt = h.ModifiedAt,
                            ModifiedBy = h.ModifiedBy
                        })
                        .ToList();

                    if (entriesToCopy.Any())
                    {
                        // Old entries first, so that the order stays chronological.
                        newElement.History.AddRange(entriesToCopy);
                    }
                }

                if (HasElementChanged(existingElement, newElement) && addNewEntry)
                {
                    newElement.History.Add(new FilledElementHistory
                    {
                        Value = existingElement.Value?.ToList() ?? new List<string?>(),
                            DeactivateMandatory = existingElement.DeactivateMandatory,
                            MandatoryDeactivatedByRuleset = existingElement.MandatoryDeactivatedByRuleset,
                            HiddenByRuleset = existingElement.HiddenByRuleset,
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

        if ((existing.DeactivateMandatory ?? false) != (newElement.DeactivateMandatory ?? false))
            return true;

        if ((existing.MandatoryDeactivatedByRuleset ?? false) != (newElement.MandatoryDeactivatedByRuleset ?? false))
            return true;

        if ((existing.HiddenByRuleset ?? false) != (newElement.HiddenByRuleset ?? false))
            return true;

        return false;
    }


    private async Task<Dictionary<Guid, HashSet<string>>> BuildChildViewAllowMapAsync(
        IEnumerable<Guid> childIds, CancellationToken ct)
    {
        var ids = childIds?.ToArray() ?? Array.Empty<Guid>();
        if (ids.Length == 0)
            return new Dictionary<Guid, HashSet<string>>();

        var links = await _dbContext.GroupParentChildLinks
            .AsNoTracking()
            .Where(l => ids.Contains(l.ChildId))
            .Select(l => new { l.ChildId, l.AllowedTemplateIdsToView })
            .ToListAsync(ct);

        var map = new Dictionary<Guid, HashSet<string>>();
        foreach (var l in links)
        {
            if (!map.TryGetValue(l.ChildId, out var set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                map[l.ChildId] = set;
            }

            foreach (var tid in l.AllowedTemplateIdsToView ?? Enumerable.Empty<string>())
            {
                if (!string.IsNullOrWhiteSpace(tid))
                    set.Add(tid.Trim());
            }
        }
        return map;
    }

    private async Task WriteOdometerEndValuesAsync(ProtocolOwner protocolOwner, TemplateOwner? templateOwner = null)
    {
        if (protocolOwner == null || protocolOwner.ProtocolModel == null)
        {
            return;
        }

        if (protocolOwner.ProtocolModel.State != ProtocolState.Approved)
        {
            return;
        }

        if (templateOwner == null)
        {
            templateOwner = await GetTemplateFromOsViaId(protocolOwner.ProtocolModel.Id, protocolOwner.ProtocolModel.version, HttpContext.RequestAborted);
            if (templateOwner == null) return;
        }

        var templateSchema = templateOwner.templateModel.Schema;
        if (templateSchema == null) return;

        var odometerElements = templateSchema
            .SelectMany(s => s.Elements ?? new List<Element>())
            .Where(e => string.Equals(e.Type, "Odometer", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (!odometerElements.Any()) return;

        var filledElements = protocolOwner.ProtocolModel.Schema?
            .SelectMany(s => s.Elements ?? new List<FilledElements>())
            .ToList() ?? new List<FilledElements>();

        foreach (var element in odometerElements)
        {
            var filled = filledElements.FirstOrDefault(fe => string.Equals(fe.ID, element.ID, StringComparison.Ordinal));
            if (filled == null || filled.Value == null) continue;

            string? vehicle = null;
            string? end = null;

            foreach (var raw in filled.Value)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                try
                {
                    var lv = JsonSerializer.Deserialize<ValueClass>(raw);
                    if (lv == null) continue;
                    if (string.Equals(lv.Type, "Vehicle", StringComparison.OrdinalIgnoreCase))
                    {
                        vehicle = lv.Value;
                    }
                    if (string.Equals(lv.Type, "End", StringComparison.OrdinalIgnoreCase))
                    {
                        end = lv.Value;
                    }
                }
                catch
                {

                }
            }

            if (string.IsNullOrWhiteSpace(end))
                continue;

            // Without a vehicle there is no odometer value.
            if (string.IsNullOrWhiteSpace(vehicle))
                continue;

            var templateId = protocolOwner.ProtocolModel.Id;
            var vehicleForId = API.Helpers.IdEscaper.EscapeForId(vehicle!);
            if (string.IsNullOrWhiteSpace(vehicleForId))
                continue;
            var docId = $"{templateId}-{element.ID}-{vehicleForId}";


            try
            {
                var shouldWrite = true;

                var getResp = await _osClient.GetAsync<OdometerEndValue>(docId, g => g.Index("odometerendvalues"), HttpContext.RequestAborted);
                    if (getResp != null && getResp.Found && getResp.Source != null)
                    {
                        var existingEnd = getResp.Source.End;
                        if (long.TryParse(existingEnd, out var existingVal) && long.TryParse(end, out var newVal))
                        {
                            // An odometer value never decreases.
                            shouldWrite = newVal > existingVal;
                        }
                        else
                        {
                            shouldWrite = true;
                        }
                    }

                if (!shouldWrite) continue;

                var od = new OdometerEndValue
                {
                    TemplateId = templateId,
                    ElementId = element.ID,
                    Vehicle = vehicle,
                    End = end,
                    usedLastInProtocolWithId = protocolOwner.Id,
                    usedLastAtDate = protocolOwner.ProtocolModel.date
                };

                await _osClient.IndexAsync(od, i => i.Index("odometerendvalues").Id(docId).Refresh(Refresh.True), HttpContext.RequestAborted);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to write odometer end for template {Template} element {Element} vehicle {Vehicle}", protocolOwner.ProtocolModel.Id, element.ID, vehicle);
            }
        }
    }

    private async Task<ActionResult?> ValidateVehicleTripReferencesAsync(
        ProtocolModel protocolModel, TemplateModel templateModel, IReadOnlyCollection<string> targetGroupIds, CancellationToken ct)
    {
        var tripElementIds = (templateModel.Schema ?? new List<Schema>())
            .SelectMany(s => s.Elements ?? new List<Element>())
            .Where(e => string.Equals(e.Type, "VehicleTrip", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.ID)
            .ToHashSet(StringComparer.Ordinal);

        if (tripElementIds.Count == 0) return null;

        var targetGuids = targetGroupIds
            .Select(g => Guid.TryParse(g, out var parsed) ? parsed : Guid.Empty)
            .Where(g => g != Guid.Empty)
            .ToHashSet();

        // Vehicles of a parent group are allowed if they are shared with subgroups, like in
        // VehicleController.GetVehiclesForGroup.
        var allowedAncestorGroupIds = new HashSet<Guid>();
        foreach (var target in targetGuids)
        {
            var ancestors = await GroupAccessHelper.GetAncestorGroupIds(_dbContext, target, ct: ct);
            allowedAncestorGroupIds.UnionWith(ancestors);
        }

        var filledElements = protocolModel.Schema?
            .SelectMany(s => s.Elements ?? new List<FilledElements>())
            ?? Enumerable.Empty<FilledElements>();

        foreach (var filled in filledElements)
        {
            if (!tripElementIds.Contains(filled.ID)) continue;

            // Same reader as in HVO.Fields.VehicleTrip.
            var v = VehicleTripValues.FromFilledElement(filled);
            if (string.IsNullOrWhiteSpace(v.VehicleId)) continue;

            if (!Guid.TryParse(v.VehicleId, out var vehicleId))
                return BadRequest("Invalid vehicle reference.");

            var vehicle = await _dbContext.Vehicles.AsNoTracking()
                .Where(x => x.Id == vehicleId)
                .Select(x => new { x.GroupId, x.IsArchived, x.IsSharedWithSubgroups })
                .FirstOrDefaultAsync(ct);

            if (vehicle == null || vehicle.IsArchived)
                return BadRequest("Vehicle is not available for the target group.");

            var isOwnTarget = targetGuids.Contains(vehicle.GroupId);
            var isSharedAncestor = vehicle.IsSharedWithSubgroups && allowedAncestorGroupIds.Contains(vehicle.GroupId);

            if (!isOwnTarget && !isSharedAncestor)
                return BadRequest("Vehicle is not available for the target group.");
        }

        return null;
    }

    private async Task WriteVehicleTripEntriesAsync(ProtocolOwner protocolOwner, TemplateOwner? templateOwner = null)
    {
        if (protocolOwner == null || protocolOwner.ProtocolModel == null)
        {
            return;
        }

        if (protocolOwner.ProtocolModel.State != ProtocolState.Approved)
        {
            return;
        }

        if (templateOwner == null)
        {
            templateOwner = await GetTemplateFromOsViaId(protocolOwner.ProtocolModel.Id, protocolOwner.ProtocolModel.version, HttpContext.RequestAborted);
            if (templateOwner == null) return;
        }

        var templateSchema = templateOwner.templateModel.Schema;
        if (templateSchema == null) return;

        var tripElements = templateSchema
            .SelectMany(s => s.Elements ?? new List<Element>())
            .Where(e => string.Equals(e.Type, "VehicleTrip", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (!tripElements.Any()) return;

        var filledElements = protocolOwner.ProtocolModel.Schema?
            .SelectMany(s => s.Elements ?? new List<FilledElements>())
            .ToList() ?? new List<FilledElements>();

        foreach (var element in tripElements)
        {
            var filled = filledElements.FirstOrDefault(fe => string.Equals(fe.ID, element.ID, StringComparison.Ordinal));
            if (filled == null || filled.Value == null) continue;

            // Same reader as in HVO.Fields.VehicleTrip, so that validation and storage always match.
            var v = VehicleTripValues.FromFilledElement(filled);
            var driverName = v.DriverName;

            if (!Guid.TryParse(v.VehicleId, out var vehicleGuid)) continue;
            if (!int.TryParse(v.Start, out var startKm) || !int.TryParse(v.End, out var endKm)) continue;
            // Local time without a time zone, stored as entered.
            if (!LocalDateTimeParser.TryParseDateTimeLenient(v.UsageStart, out var usageStart) || !LocalDateTimeParser.TryParseDateTimeLenient(v.UsageEnd, out var usageEnd)) continue;
            if (string.IsNullOrWhiteSpace(driverName)) continue; // Already checked by the field.

            try
            {
                var vehicle = await _dbContext.Vehicles.FirstOrDefaultAsync(v => v.Id == vehicleGuid, HttpContext.RequestAborted);
                // The vehicle can be archived after the protocol was sent.
                if (vehicle == null || vehicle.IsArchived) continue;

                Guid? driverUserId = null;
                if (Guid.TryParse(v.DriverUserId, out var parsedDriverId)
                    && await _dbContext.UserEntities.AnyAsync(u => u.Id == parsedDriverId, HttpContext.RequestAborted))
                {
                    driverUserId = parsedDriverId;
                }

                Guid? coDriverUserId = null;
                if (Guid.TryParse(v.CoDriverUserId, out var parsedCoDriverId)
                    && await _dbContext.UserEntities.AnyAsync(u => u.Id == parsedCoDriverId, HttpContext.RequestAborted))
                {
                    coDriverUserId = parsedCoDriverId;
                }

                var entry = await _dbContext.VehicleTripEntries.FirstOrDefaultAsync(
                    e => e.ProtocolId == protocolOwner.Id && e.ElementId == element.ID, HttpContext.RequestAborted);

                var isNew = entry == null;
                var previousEndKm = entry?.EndKm;
                entry ??= new VehicleTripEntry { Id = Guid.NewGuid(), ProtocolId = protocolOwner.Id, ElementId = element.ID };

                entry.VehicleId = vehicleGuid;
                entry.GroupId = vehicle.GroupId;
                entry.TemplateId = protocolOwner.ProtocolModel.Id;
                entry.DriverUserId = driverUserId;
                entry.DriverName = driverName;
                entry.CoDriverUserId = coDriverUserId;
                entry.CoDriverName = string.IsNullOrWhiteSpace(v.CoDriverName) ? null : v.CoDriverName;
                entry.UsageStart = usageStart;
                entry.UsageEnd = usageEnd;
                entry.Purpose = v.Purpose ?? string.Empty;
                entry.StartKm = startKm;
                entry.EndKm = endKm;
                entry.DrivenKm = endKm - startKm;

                if (isNew)
                    _dbContext.VehicleTripEntries.Add(entry);

                // The highest value counts, because protocols are not always approved in order.
                if (vehicle.CurrentOdometerKm is null || endKm > vehicle.CurrentOdometerKm)
                {
                    vehicle.CurrentOdometerKm = endKm;
                }
                else if (!isNew && previousEndKm == vehicle.CurrentOdometerKm && endKm < previousEndKm)
                {
                    // A correction lowered the highest value. The changed entry is not saved yet, so the other
                    // entries are queried and compared with the new value.
                    var maxOtherEnd = await _dbContext.VehicleTripEntries
                        .Where(e => e.VehicleId == vehicleGuid && e.Id != entry.Id)
                        .MaxAsync(e => (int?)e.EndKm, HttpContext.RequestAborted);
                    vehicle.CurrentOdometerKm = Math.Max(endKm, maxOtherEnd ?? vehicle.InitialOdometerKm ?? endKm);
                }

                await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to write vehicle trip entry for template {Template} element {Element} vehicle {Vehicle}", protocolOwner.ProtocolModel.Id, element.ID, v.VehicleId);

                // Otherwise the next field would save the failed entries again.
                _dbContext.ChangeTracker.Clear();
            }
        }
    }
}
