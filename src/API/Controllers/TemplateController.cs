// TODO: pages are currently not used
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using API.Data;
using API.Data.Mappers;
using API.Data.Mappers.GroupMapperDTOs;
using API.Filters;
using API.Queries;
using API.Validator;
using Asp.Versioning;
using HVO.Domain;
using HVO.Domain.Conditions;
using HVO.Domain.Data;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Minio;
using Minio.DataModel;
using Minio.DataModel.Args;
using Minio.Exceptions;
using OpenSearch.Client;

namespace API.Controllers;



[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/template"), Authorize]
[EncryptedRequest(Required = true)]
[E2eeBinaryRequest]
[NormalizeTemplateConditions]
public class TemplateController : ControllerBase
{
    private readonly ILogger<TemplateController> _logger;
    private readonly IMinioClient _minioClient;
    private readonly IOpenSearchClient _osClient;
    private readonly string BucketName;
    private readonly IMediator _mediator;
    private readonly ApplicationDbContext _dbContext;

    public TemplateController(ILogger<TemplateController> logger, IMinioClient minioClient, IOpenSearchClient osClient,
        ApplicationDbContext dbContext, IMediator mediator, IConfiguration? configuration = null)
    {
        _logger = logger;
        _minioClient = minioClient;
        _osClient = osClient;
        _dbContext = dbContext;
        _mediator = mediator;
        // Some storage providers only offer one bucket with a fixed name.
        BucketName = configuration?["TemplatesBucketName"] ?? "templates";
        EnsureVersionedBucketExists()
            .GetAwaiter()
            .GetResult();
    }

    // Every version has its own key, because not every bucket supports versions.
    private static string VersionedObjectKey(string id, int version) => $"{id}/v{version}";

    private async Task EnsureVersionedBucketExists()
    {
        try
        {
            bool exists = false;
            try
            {
                exists = await _minioClient.BucketExistsAsync(
                    new BucketExistsArgs() { IsBucketCreationRequest = false }.WithBucket(BucketName));
            }
            catch (MinioException mex)
            {
                // Creating the bucket below also works if it already exists.
                _logger.LogWarning(mex, "BucketExistsAsync failed for bucket {BucketName}. Will attempt creation.\nMessage: {Message}", BucketName, mex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Unexpected error while checking existence of bucket {BucketName}. Will attempt creation.", BucketName);
            }

            if (!exists)
            {
                try
                {
                    var makeBucketArgs = new MakeBucketArgs().WithBucket(BucketName);
                    await _minioClient.MakeBucketAsync(makeBucketArgs);
                }
                catch (MinioException mex)
                {
                    var msg = mex.Message ?? string.Empty;
                    if (msg.Contains("Bucket already owned by you", StringComparison.OrdinalIgnoreCase) ||
                        msg.Contains("BucketAlreadyOwnedByYou", StringComparison.OrdinalIgnoreCase))
                    {
                        // The bucket already exists.
                        _logger.LogInformation(mex, "Bucket already owned by you for {BucketName}. Continuing.", BucketName);
                    }
                    else
                    {
                        _logger.LogError(mex, "Failed to create bucket {BucketName}. Continuing without interrupting startup.", BucketName);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Unexpected exception when creating bucket {BucketName}. Continuing.", BucketName);
                }

                try
                {
                    var setVersioningArgs = new SetVersioningArgs().WithBucket(BucketName)
                        .WithVersioningEnabled();
                    await _minioClient.SetVersioningAsync(setVersioningArgs);
                }
                catch (MinioException mex)
                {
                    var msg = mex.Message ?? string.Empty;
                    if (msg.Contains("Bucket already owned by you", StringComparison.OrdinalIgnoreCase) ||
                        msg.Contains("BucketAlreadyOwnedByYou", StringComparison.OrdinalIgnoreCase) ||
                        msg.Contains("VersioningConfigurationNotSupported", StringComparison.OrdinalIgnoreCase))
                    {
                        _logger.LogInformation(mex, "SetVersioningAsync: Non-fatal MinIO response for {BucketName}. Continuing.", BucketName);
                    }
                    else
                    {
                        _logger.LogWarning(mex, "Failed to set versioning for bucket {BucketName}. Continuing.", BucketName);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Unexpected exception when setting versioning for bucket {BucketName}. Continuing.", BucketName);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception in EnsureVersionedBucketExists. Continuing without bucket initialization.");
        }
    }

    [HttpPost, Route(""), Authorize]
    public async Task<IActionResult> Post([FromBody] TemplateModel postTemplateModel,
        ApplicationDbContext applicationDbContext)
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
        var userGroupIds = foundUser.GroupRoles
            .Select(x => x.Group.Id.ToString())
            .ToHashSet(StringComparer.Ordinal);

        var incomingGroupIds = postTemplateModel.GroupIds?.ToHashSet(StringComparer.Ordinal) ?? new();

        var authorizedGroupIds = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            requiredGroupPermissions: new[] { PermissionIdentifiers.WriteTemplates }
        ).Select(gid => gid.ToString()).ToHashSet(StringComparer.Ordinal);

        var allowedGroupIds = incomingGroupIds.Intersect(authorizedGroupIds).ToList();

        if (allowedGroupIds.Count == 0)
        {
            return Forbid();
        }

        postTemplateModel.GroupIds = allowedGroupIds;

        // Old apps, exports and predefined templates can still send rules. They are converted, and the warnings of
        // the conversion are stored. Warnings sent by the client are ignored.
        postTemplateModel.ConversionWarnings = LegacyRulesetConverter.PrepareForStorage(postTemplateModel);

        var valid = new TemplateValidator().ValidateTemplateModel(postTemplateModel);
        if (!valid)
        {
            return BadRequest("Template is invalid");
        }

        TemplateOwner templateOwner = new()
        {
            templateModel = postTemplateModel,
            userID = foundUser.Id.ToString(),
            groupID = postTemplateModel.GroupIds,
            version = 0,
            isPredefined = postTemplateModel.IsPredefined,
            editInExpertMode = postTemplateModel.EditInExpertMode,
            predefined = postTemplateModel.Predefined
        };
        templateOwner.templateModel = postTemplateModel;
        var response = await _osClient.IndexAsync(templateOwner, i => i.Index("templates"), HttpContext.RequestAborted);
        if (!response.IsValid)
        {
            return StatusCode(500, "Template could not be saved");
        }

        templateOwner.Id = response.Id;

        var memoryStream = new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(templateOwner)));
        var res = await _minioClient.PutObjectAsync(new PutObjectArgs().WithBucket(BucketName)
                .WithObject(VersionedObjectKey(response.Id, templateOwner.version))
                .WithStreamData(memoryStream)
                .WithObjectSize(memoryStream.Length)
                .WithContentType("application/json")
            ,
            HttpContext.RequestAborted);

        if (res.ResponseStatusCode != HttpStatusCode.OK)
        {
            return BadRequest("Couldn't save doc");
        }

        return Ok(response.Id);
    }

    [HttpGet, Authorize, Route("")] // Templates of the own groups and templates that a parent group shares with them
    public async Task<ActionResult<ICollection<TemplateOwner>>> Get(IOpenSearchClient openSearchClient)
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

        var authorizedGroupIds = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            dbContext: _dbContext,
            requiredGroupPermissions: new[] { PermissionIdentifiers.ReadTemplates }
        ).ToHashSet();

        if (authorizedGroupIds.Count == 0)
            return Ok(Array.Empty<TemplateOwner>());

        var allowedIds = new HashSet<string>(StringComparer.Ordinal);

        var allowedLists = await (
            from l  in _dbContext.GroupParentChildLinks.AsNoTracking()
            join pg in _dbContext.Groups.AsNoTracking() on l.ParentId equals pg.Id
            join cg in _dbContext.Groups.AsNoTracking() on l.ChildId  equals cg.Id
            where !pg.IsArchived && !cg.IsArchived
                && authorizedGroupIds.Contains(l.ChildId)
                && l.AllowedTemplateIdsToView != null
            select l.AllowedTemplateIdsToView
        ).ToListAsync(HttpContext.RequestAborted);

        foreach (var list in allowedLists)
            foreach (var tid in list)
                if (!string.IsNullOrWhiteSpace(tid))
                    allowedIds.Add(tid.Trim());

        var groupTerms = authorizedGroupIds.Select(g => g.ToString()).ToArray();

        var response = await openSearchClient.SearchAsync<TemplateOwner>(d => d
        .Index("templates")
        .Size(10_000)
        .Query(q => q.Bool(b => b
            .Should(
                s => s.Terms(t => t.Field("groupID.keyword").Terms(groupTerms)),
                s => allowedIds.Count == 0
                        ? s.MatchNone()
                        : s.Ids(i => i.Values(allowedIds))
            )
            .MinimumShouldMatch(1)
            .MustNot(mn => mn.Term(t => t.Field("isDeleted").Value(true)))
        ))
        .TrackTotalHits(true),
        HttpContext.RequestAborted);

        if (!response.IsValid)
        {
            _logger.LogError("OpenSearch request failed: {ErrorType}", response.ServerError?.Error?.Type);
            return BadRequest();
        }

        var templateOwners = response.Hits.Select(x =>
        {
            var to = x.Source;
            to.Id = x.Id;
            return to;
        }).ToList();

        return Ok(templateOwners);
    }

    // TODO: deleted protocols should not be returned here
        [HttpGet, Authorize, Route("statistics")] // TODO: remove AllowedTemplateIdsToView?
        public async Task<ActionResult<ICollection<TemplateOwnerWithGroups>>> GetAllTemplatesForStatistics(IOpenSearchClient openSearchClient,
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
        if (foundUser.HasPermission<ApplicationPermission>(PermissionIdentifiers.ReadStatistics))
        {
            var response = await openSearchClient.SearchAsync<TemplateOwner>(s => s
                .Index("templates")
                .Size(10_000)
                .Query(q => q.Bool(b => b
                    .MustNot(mn => mn.Term(t => t.Field("isDeleted").Value(true)))
                )), HttpContext.RequestAborted);

            if (!response.IsValid)
            {
                _logger.LogError("OpenSearch request failed: {ErrorType}", response.ServerError?.Error?.Type);
                return BadRequest();
            }

            if (response.Documents.Count == 0)
                return NotFound();

            var templates = response.Hits.Select(hit =>
            {
                var doc = hit.Source;
                doc.Id = hit.Id;
                return doc;
            }).ToList();

            var allGroupIdStrings = templates
                .SelectMany(t => (t.groupID ?? new List<string>()))
                .SelectMany(entry => entry.Split(',', StringSplitOptions.RemoveEmptyEntries))
                .Select(p => p.Trim())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var groupNameMap = new Dictionary<string, string>(StringComparer.Ordinal);
            if (allGroupIdStrings.Count > 0)
            {
                var parsedGuids = allGroupIdStrings
                    .Select(s => Guid.TryParse(s, out var g) ? (Guid?)g : null)
                    .Where(g => g.HasValue)
                    .Select(g => g!.Value)
                    .Distinct()
                    .ToList();

                var groups = await _dbContext.Groups.AsNoTracking()
                    .Where(g => parsedGuids.Contains(g.Id))
                    .Select(g => new { g.Id, g.Name })
                    .ToListAsync(HttpContext.RequestAborted);

                foreach (var g in groups)
                    groupNameMap[g.Id.ToString()] = g.Name ?? string.Empty;
            }

            var result = templates.Select(t => new TemplateOwnerWithGroups
            {
                Id = t.Id,
                templateModel = t.templateModel,
                userID = t.userID,
                groupID = t.groupID,
                version = t.version,
                OwnerGroups = (t.groupID ?? new List<string>())
                    .SelectMany(entry => entry.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    .Select(p => p.Trim())
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Select(id => new TemplateGroupInfo(id, groupNameMap.TryGetValue(id, out var nm) ? nm : string.Empty))
                    .GroupBy(g => g.Id, StringComparer.Ordinal)
                    .Select(g => g.First())
                    .ToList(),
            }).ToList();

            return Ok(result);
        }

        var authorizedGroupIds = GroupAccessHelper.GetStatisticGroupIds(
                foundUser, _dbContext, includeChildGroups: true
            ).ToHashSet(); // Includes archived groups

        if (!authorizedGroupIds.Any())
            return Forbid();

        var allowedIds = new HashSet<string>(StringComparer.Ordinal);

        var allowedLists = await _dbContext.GroupParentChildLinks
            .AsNoTracking()
            .Where(l => authorizedGroupIds.Contains(l.ChildId))
            .Select(l => new { l.AllowedTemplateIdsToView })
            .ToListAsync(HttpContext.RequestAborted);

        foreach (var list in allowedLists)
        {
            if (list.AllowedTemplateIdsToView is { Count: > 0 })
            {
                foreach (var tid in list.AllowedTemplateIdsToView)
                    if (!string.IsNullOrWhiteSpace(tid))
                        allowedIds.Add(tid.Trim());
            }
        }

        var groupTerms = authorizedGroupIds.Select(g => g.ToString()).ToArray();

        var groupScopedResponse = await openSearchClient.SearchAsync<TemplateOwner>(descriptor => descriptor
            .Index("templates")
            .Size(10_000)
            .Query(q => q.Bool(b => b
                .Should(
                    s => s.Terms(t => t.Field("groupID.keyword").Terms(groupTerms)),
                    s => allowedIds.Count == 0 ? s.MatchNone() : s.Ids(i => i.Values(allowedIds))
                )
                .MinimumShouldMatch(1)
                .MustNot(mn => mn.Term(t => t.Field("isDeleted").Value(true)))
            )), HttpContext.RequestAborted);

        if (!groupScopedResponse.IsValid)
        {
            _logger.LogError("OpenSearch request failed: {ErrorType}", groupScopedResponse.ServerError?.Error?.Type);
            return BadRequest();
        }

        if (groupScopedResponse.Documents.Count == 0)
            return NotFound();

        var scopedTemplates = groupScopedResponse.Hits.Select(hit =>
        {
            var doc = hit.Source;
            doc.Id = hit.Id;
            return doc;
        }).ToList();

        var allGroupIdStringsScoped = scopedTemplates
            .SelectMany(t => (t.groupID ?? new List<string>()))
            .SelectMany(entry => entry.Split(',', StringSplitOptions.RemoveEmptyEntries))
            .Select(p => p.Trim())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var groupNameMapScoped = new Dictionary<string, string>(StringComparer.Ordinal);
        if (allGroupIdStringsScoped.Count > 0)
        {
            var parsedGuidsScoped = allGroupIdStringsScoped
                .Select(s => Guid.TryParse(s, out var g) ? (Guid?)g : null)
                .Where(g => g.HasValue)
                .Select(g => g!.Value)
                .Distinct()
                .ToList();

            var groupsScoped = await _dbContext.Groups.AsNoTracking()
                .Where(g => parsedGuidsScoped.Contains(g.Id))
                .Select(g => new { g.Id, g.Name })
                .ToListAsync(HttpContext.RequestAborted);

            foreach (var g in groupsScoped)
                groupNameMapScoped[g.Id.ToString()] = g.Name ?? string.Empty;
        }

        var scopedResults = scopedTemplates.Select(t => new TemplateOwnerWithGroups
        {
            Id = t.Id,
            templateModel = t.templateModel,
            userID = t.userID,
            groupID = t.groupID,
            version = t.version,
            OwnerGroups = (t.groupID ?? new List<string>())
                .SelectMany(entry => entry.Split(',', StringSplitOptions.RemoveEmptyEntries))
                .Select(p => p.Trim())
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => new TemplateGroupInfo(id, groupNameMapScoped.TryGetValue(id, out var nm) ? nm : string.Empty))
                .GroupBy(g => g.Id, StringComparer.Ordinal)
                .Select(g => g.First())
                .ToList(),
        }).ToList();

        return Ok(scopedResults);
    }

    [HttpGet, Authorize, Route("editable")]
    public async Task<ActionResult<ICollection<TemplateOwner>>> GetEditable(IOpenSearchClient openSearchClient,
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

        var authorizedGroupIds = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            dbContext: _dbContext,
            requiredGroupPermissions: new[] { PermissionIdentifiers.WriteTemplates }
        ).Select(g => g.ToString()).ToList();

        if (!authorizedGroupIds.Any())
        {
            return Ok(new List<TemplateOwner>());
        }

        var response = await openSearchClient.SearchAsync<TemplateOwner>(descriptor => descriptor
                .Index("templates")
                .Size(10_000)
                .Query(q => q.Bool(b => b
                    .Must(
                        m => m.Terms(t => t
                            .Field("groupID.keyword")
                            .Terms(authorizedGroupIds)))
                    .MustNot(mn => mn.Term(t => t.Field("isDeleted").Value(true)))))
                    , HttpContext.RequestAborted);

        if (!response.IsValid)
        {
            _logger.LogError("OpenSearch request failed: {ErrorType}", response.ServerError?.Error?.Type);
            return BadRequest();
        }

        if (response.Documents.Count == 0)
        {
            return NotFound();
        }

        var templateOwners = response.Hits.Select(x =>
        {
            var to = x.Source;
            to.Id = x.Id;
            return to;
        });

        return Ok(templateOwners);
    }

    // Folder with the predefined templates. API.csproj copies it into the image.
    private static readonly string PredefinedTemplatesDirectory =
        Path.Combine(AppContext.BaseDirectory, "PredefinedTemplates");

    [HttpGet, Authorize, Route("predefined")]
    public async Task<ActionResult<ICollection<PredefinedTemplate>>> GetPredefined()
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

        var authorizedGroupIds = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            dbContext: _dbContext,
            requiredGroupPermissions: new[] { PermissionIdentifiers.WriteTemplates }
        );

        if (!authorizedGroupIds.Any())
        {
            return Ok(Array.Empty<PredefinedTemplate>());
        }

        if (!Directory.Exists(PredefinedTemplatesDirectory))
        {
            return Ok(Array.Empty<PredefinedTemplate>());
        }

        var predefinedTemplates = new List<PredefinedTemplate>();
        foreach (var filePath in Directory.EnumerateFiles(PredefinedTemplatesDirectory, "*.json")
                     .OrderBy(f => f, StringComparer.Ordinal))
        {
            var json = await System.IO.File.ReadAllTextAsync(filePath, HttpContext.RequestAborted);

            var predefinedTemplate = JsonSerializer.Deserialize<PredefinedTemplate>(json);
            if (predefinedTemplate is null || string.IsNullOrWhiteSpace(predefinedTemplate.Id) || predefinedTemplate.TemplateModel is null)
            {
                _logger.LogWarning("Predefined template file {File} is missing Id/Version/TemplateModel and was skipped.", filePath);
                continue;
            }

            predefinedTemplate.TemplateModel.IsPredefined = true;
            predefinedTemplate.TemplateModel.Predefined =
                new PredefinedTemplateReference { Id = predefinedTemplate.Id, Version = predefinedTemplate.Version };

            predefinedTemplates.Add(predefinedTemplate);
        }

        return Ok(predefinedTemplates);
    }

    private static object GetExpertModeComparisonSnapshot(TemplateModel m) => new
    {
        m.Language,
        m.ApprovalProcess,
        m.NameFieldOfProtocol,
        m.GroupIds,
        m.Actions,
        m.Schema,
        m.IsPredefined,
        m.Predefined
    };

    [HttpGet, Authorize, Route("{id}")]
    public async Task<ActionResult<ICollection<TemplateOwner>>> Get(IOpenSearchClient openSearchClient,
        [FromRoute] string id)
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

        var resp = await _osClient.SearchAsync<TemplateOwner>(s => s
            .Index("templates")
            .Size(1)
            .Query(q => q.Ids(i => i.Values(id))),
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
        var template = hit.Source;
        template.Id = hit.Id;

        var isOwner = string.Equals(template.userID, foundUser.Id.ToString(), StringComparison.Ordinal);
        if (isOwner)
        {
            var templateGroupsGuids = template.groupID
                .SelectMany(entry => entry.Split(',', StringSplitOptions.RemoveEmptyEntries))
                .Select(part => Guid.TryParse(part.Trim(), out var g) ? g : Guid.Empty)
                .Where(g => g != Guid.Empty)
                .ToList();

            var ownerGroupGuids = foundUser.GroupRoles.Select(gr => gr.Group.Id).ToList();

            if (templateGroupsGuids.Any(g => ownerGroupGuids.Contains(g)))
            {
                return Ok(new List<TemplateOwner> { template });
            }
        }

        var userGroupGuids = foundUser.GroupRoles.Select(gr => gr.Group.Id).ToList();

        // Shared by a parent group
        var allowedViaViewOrEvaluate = await _dbContext.GroupParentChildLinks
            .AsNoTracking()
            .Where(l => userGroupGuids.Contains(l.ChildId) && (
                (l.AllowedTemplateIdsToView != null && l.AllowedTemplateIdsToView.Contains(id))
                || (l.AllowedTemplateIdsToEvaluate != null && l.AllowedTemplateIdsToEvaluate.Contains(id))
            ))
            .AnyAsync(HttpContext.RequestAborted);

        if (allowedViaViewOrEvaluate)
        {
            return Ok(new List<TemplateOwner> { template });
        }

        // Allowed through the right in a group, also in archived groups.
        var templateGroupGuids = template.groupID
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

        return Ok(new List<TemplateOwner> { template });
    }

    [HttpGet, Authorize, Route("{id}/{templateVersion:int}")]
    public async Task<ActionResult<ICollection<TemplateOwner>>> Get(
        [FromRoute] string id, [FromRoute] int templateVersion, CancellationToken ct)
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
        var userGroupGuids = foundUser.GroupRoles.Select(gr => gr.Group.Id).ToArray();

        var templateOwner = await GetTemplateFromOs(userGroups, id,
            templateVersion, HttpContext.RequestAborted);

        bool allowedViaView = false;

        if (templateOwner is null)
        {
            var links = await _dbContext.GroupParentChildLinks
                .AsNoTracking()
                .Where(l => userGroupGuids.Contains(l.ChildId))
                .Select(l => new { l.ChildId, l.AllowedTemplateIdsToView, l.AllowedTemplateIdsToEvaluate })
                .ToListAsync(ct);

            allowedViaView = links.Any(l =>
                ((l.AllowedTemplateIdsToView ?? new List<string>())
                    .Any(tid => string.Equals(tid?.Trim(), id, StringComparison.Ordinal)))
                || ((l.AllowedTemplateIdsToEvaluate ?? new List<string>())
                    .Any(tid => string.Equals(tid?.Trim(), id, StringComparison.Ordinal)))
            );

            if (allowedViaView)
            {
                templateOwner = await GetTemplateFromOsViaId(id, templateVersion, ct);
            }
            // A user can still open the template of an own protocol.
            if (templateOwner is null)
            {
                var protoResp = await _osClient.SearchAsync<ProtocolOwner>(s => s
                    .Index("protocols")
                    .Size(1)
                    .Query(q => q.Bool(b => b.Must(
                        m => m.Term(t => t.Field(f => f.ProtocolModel.Id).Value(id)),
                        m => m.Term(t => t.Field(f => f.ProtocolModel.version).Value(templateVersion)),
                        m => m.Term(t => t.Field(f => f.userID).Value(foundUser.Id.ToString()))
                    ))), ct);

                if (protoResp?.IsValid == true && protoResp.Hits.Count > 0)
                {
                    templateOwner = await GetTemplateFromOsViaId(id, templateVersion, ct);
                }
            }
        }

        if (templateOwner == null || templateOwner.version != templateVersion)
            return NotFound("Document could not be found");

        var isOwner = string.Equals(templateOwner.userID, foundUser.Id.ToString(), StringComparison.Ordinal);
        var ownerInGroup = false;
        bool hasDirectAccess = false;

        if (isOwner)
        {
            var ownerGroupGuids = templateOwner.groupID
                .SelectMany(entry => entry.Split(',', StringSplitOptions.RemoveEmptyEntries))
                .Select(part => Guid.TryParse(part.Trim(), out var g) ? g : Guid.Empty)
                .Where(g => g != Guid.Empty)
                .ToList();

            var groupGuids = foundUser.GroupRoles.Select(gr => gr.Group.Id).ToList();
            ownerInGroup = ownerGroupGuids.Any(g => groupGuids.Contains(g));
        }

        if (!isOwner)
        {
            var groupGuids = templateOwner.groupID.Select(Guid.Parse).ToList();
            var directAuthorizedGroups = GroupAccessHelper.GetAuthorizedGroupIds(
                foundUser,
                requiredGroupPermissions: new[] { PermissionIdentifiers.ReadTemplates },
                dbContext: _dbContext,
                includeArchivedGroups: true
            ).ToHashSet();

            hasDirectAccess = groupGuids.Any(g => directAuthorizedGroups.Contains(g));
        }

        if (!(ownerInGroup || hasDirectAccess || allowedViaView))
            return Forbid();

        return Ok(new List<TemplateOwner> { templateOwner });
    }

    // Returns the fields of all versions of a template. If a field is in several versions, the newest one counts.
    // "purpose=search" also returns the options and whether free text is allowed.
    [HttpGet, Authorize, Route("{id}/fields/all-versions")]
    public async Task<ActionResult<ICollection<FieldAllVersionsDto>>> GetAllFieldVersions(
        [FromRoute] string id,
        [FromQuery] FieldVersionsPurpose purpose = FieldVersionsPurpose.Analysis,
        CancellationToken ct = default)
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

        var resp = await _osClient.SearchAsync<TemplateOwner>(s => s
            .Index("templates")
            .Size(1)
            .Query(q => q.Ids(i => i.Values(id))),
            ct);

        if (!resp.IsValid)
        {
            return BadRequest("Invalid Request");
        }

        if (resp.Hits.Count == 0)
        {
            return NotFound("Document could not be found");
        }

        var hit = resp.Hits.First();
        var currentTemplate = hit.Source;
        currentTemplate.Id = hit.Id;

        // Same access as for the statistics: ReadStatistics instead of ReadTemplates.
        var hasAccess = foundUser.HasPermission<ApplicationPermission>(PermissionIdentifiers.ReadStatistics);

        if (!hasAccess)
        {
            var authorizedGroupIds = GroupAccessHelper.GetStatisticGroupIds(
                foundUser, _dbContext, includeChildGroups: true
            ).ToHashSet();

            var templateGroupGuids = currentTemplate.groupID
                .SelectMany(entry => entry.Split(',', StringSplitOptions.RemoveEmptyEntries))
                .Select(part => Guid.TryParse(part.Trim(), out var g) ? g : Guid.Empty)
                .Where(g => g != Guid.Empty)
                .ToHashSet();

            hasAccess = templateGroupGuids.Overlaps(authorizedGroupIds);

            if (!hasAccess)
            {
                // Shared by a parent group
                hasAccess = await _dbContext.GroupParentChildLinks
                    .AsNoTracking()
                    .Where(l => authorizedGroupIds.Contains(l.ChildId)
                        && l.AllowedTemplateIdsToView != null
                        && l.AllowedTemplateIdsToView.Contains(id))
                    .AnyAsync(ct);
            }
        }

        if (!hasAccess)
        {
            return Forbid();
        }

        var historicalTemplates = await LoadAllVersionsFromMinioAsync(id, ct);

        // Templates of older servers have an object without a version in its name, and then the list is incomplete.
        // Missing versions are loaded one by one.
        var loadedVersions = historicalTemplates.Select(t => t.version).ToHashSet();
        for (var version = 0; version <= currentTemplate.version; version++)
        {
            if (loadedVersions.Contains(version))
            {
                continue;
            }

            try
            {
                var (versionedTemplate, _) = await _mediator.Send(
                    new QueryArchivedTemplate(BucketName, VersionedObjectKey(id, version), null), ct);
                if (versionedTemplate is not null)
                {
                    historicalTemplates.Add(versionedTemplate);
                }
            }
            catch (ObjectNotFoundException)
            {
                // The version does not exist.
            }
        }

        // Without a history, the current version is used.
        if (historicalTemplates.Count == 0)
        {
            historicalTemplates.Add(currentTemplate);
        }

        historicalTemplates.Sort((a, b) => a.version.CompareTo(b.version));

        var fieldMap = new Dictionary<string, (string Name, string Type, int FirstSeen, int LastSeen)>(StringComparer.Ordinal);

        // Only the search needs the options.
        var collectSearchFields = purpose == FieldVersionsPurpose.Search;
        var optionsMap = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var ownTextMap = new Dictionary<string, bool>(StringComparer.Ordinal);

        foreach (var template in historicalTemplates)
        {
            var elements = (template.templateModel?.Schema ?? new List<Schema>())
                .SelectMany(schema => schema.Elements ?? new List<Element>());

            foreach (var element in elements)
            {
                if (string.IsNullOrWhiteSpace(element.ID))
                {
                    continue;
                }

                fieldMap[element.ID] = fieldMap.TryGetValue(element.ID, out var existing)
                    ? (element.Name, element.Type, existing.FirstSeen, template.version)
                    : (element.Name, element.Type, template.version, template.version);

                if (!collectSearchFields)
                {
                    continue;
                }

                if (element.Options is { Count: > 0 })
                {
                    if (!optionsMap.TryGetValue(element.ID, out var options))
                    {
                        options = new List<string>();
                        optionsMap[element.ID] = options;
                    }

                    foreach (var option in element.Options)
                    {
                        if (!string.IsNullOrWhiteSpace(option) &&
                            !options.Contains(option, StringComparer.Ordinal))
                        {
                            options.Add(option);
                        }
                    }
                }

                // Free text is allowed if one of the versions allowed it.
                var ownTextInThisVersion = element.OwnText == true;
                ownTextMap[element.ID] = ownTextMap.TryGetValue(element.ID, out var existingOwnText)
                    ? existingOwnText || ownTextInThisVersion
                    : ownTextInThisVersion;
            }
        }

        var currentFieldIds = (currentTemplate.templateModel?.Schema ?? new List<Schema>())
            .SelectMany(schema => schema.Elements ?? new List<Element>())
            .Select(element => element.ID)
            .Where(fieldId => !string.IsNullOrWhiteSpace(fieldId))
            .ToHashSet(StringComparer.Ordinal);

        var result = fieldMap
            .Select(entry => new FieldAllVersionsDto(
                Id: entry.Key,
                Name: entry.Value.Name,
                Type: entry.Value.Type,
                ActiveInCurrentVersion: currentFieldIds.Contains(entry.Key),
                FirstSeenVersion: entry.Value.FirstSeen,
                LastSeenVersion: entry.Value.LastSeen,
                Options: collectSearchFields && optionsMap.TryGetValue(entry.Key, out var options)
                    ? options
                    : null,
                OwnText: collectSearchFields && ownTextMap.TryGetValue(entry.Key, out var ownText)
                    ? ownText
                    : null))
            .OrderBy(f => f.Id, StringComparer.Ordinal)
            .ToList();

        return Ok(result);
    }

    // Loads all stored versions of a template.
    private async Task<List<TemplateOwner>> LoadAllVersionsFromMinioAsync(
        string id,
        CancellationToken ct)
    {
        var listObjectsArgs = new ListObjectsArgs();
        listObjectsArgs
            .WithRecursive(true)
            ?.WithBucket(BucketName)
            ?.WithPrefix(id)
            ?.WithVersions(true);

        var templates = new List<TemplateOwner>();
        var versions = _minioClient.ListObjectsEnumAsync(listObjectsArgs, ct);

        if (versions is null)
        {
            return templates;
        }

        var versionedPrefix = $"{id}/v";

        await foreach (var item in versions.WithCancellation(ct))
        {
            TemplateOwner? archivedTemplate;

            if (string.Equals(item.Key, id, StringComparison.Ordinal))
            {
                // Older version without its own key
                (archivedTemplate, _) = await _mediator.Send(
                    new QueryArchivedTemplate(BucketName, id, item.VersionId), ct);
            }
            else if (item.Key.StartsWith(versionedPrefix, StringComparison.Ordinal))
            {
                // The version is part of the key.
                (archivedTemplate, _) = await _mediator.Send(
                    new QueryArchivedTemplate(BucketName, item.Key, null), ct);
            }
            else
            {
                // The prefix can also match other templates.
                continue;
            }

            if (archivedTemplate is not null)
            {
                templates.Add(archivedTemplate);
            }
        }

        return templates;
    }

    [HttpPut, Authorize, Route("{id}")]
    public async Task<IActionResult> Put(
        [FromBody] TemplateModel templateModel,
        [FromRoute] string id)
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

        var authorizedGroupGuids = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            dbContext: _dbContext,
            requiredGroupPermissions: new[] { PermissionIdentifiers.WriteTemplates },
            observeParentsAndAdd: true, // With EditHierarchy, a template can also be shared with subgroups.
            includeArchivedGroups: true
        ).ToHashSet();

        var nonArchivedIds = _dbContext.Groups.AsNoTracking()
            .Where(g => !g.IsArchived)
            .Select(g => g.Id)
            .ToHashSet();

        authorizedGroupGuids.IntersectWith(nonArchivedIds);

        var authorizedGroupIdsAsString = authorizedGroupGuids.Select(g => g.ToString()).ToArray();
        var response = await SearchTemplateOwner(_osClient, authorizedGroupIdsAsString, id, HttpContext.RequestAborted);
        if (!response.IsValid)
        {
            return BadRequest();
        }

        if (response.Documents.Count == 0)
        {
            return NotFound();
        }

        // Only templates of an own group with WriteTemplates can be edited.
        // EditHierarchy only allows to add or remove subgroups.
        var ownGroupGuids = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            dbContext: _dbContext,
            requiredGroupPermissions: new[] { PermissionIdentifiers.WriteTemplates }
        ).ToHashSet();

        var storedGroupGuids = response.Documents.First().groupID
            .Select(g => Guid.TryParse(g, out var parsed) ? parsed : Guid.Empty);

        if (!storedGroupGuids.Any(ownGroupGuids.Contains))
        {
            return NotFound();
        }

        // Warnings that are still open in the app. Older apps send null, then nothing changes.
        var openWarnings = templateModel.ConversionWarnings;
        var requestWarnings = LegacyRulesetConverter.PrepareForStorage(templateModel);

        var valid = new TemplateValidator().ValidateTemplateModel(templateModel);
        if (!valid)
        {
            return BadRequest("Template is invalid");
        }

        var previous = response.Documents.First();

        // The stored version can still have old rules. It is converted, so that both have the same format.
        LegacyRulesetConverter.Normalize(previous.templateModel);
        templateModel.ConversionWarnings = LegacyRulesetConverter.UpdateWarnings(
            templateModel, previous.templateModel.ConversionWarnings, openWarnings, requestWarnings);

        // Warnings can also be marked as done in the simple mode, so they are not compared.
        if (previous.isPredefined && !templateModel.EditInExpertMode)
        {
            var previousSnapshot = JsonSerializer.Serialize(GetExpertModeComparisonSnapshot(previous.templateModel));
            var newSnapshot = JsonSerializer.Serialize(GetExpertModeComparisonSnapshot(templateModel));

            if (previousSnapshot != newSnapshot)
            {
                return BadRequest("Im einfachen Modus koennen bei einem vordefinierten Template nur Name und Description geaendert werden. Fuer alle anderen Aenderungen bitte EditInExpertMode aktivieren.");
            }
        }

        if (templateModel.GroupIds == null || templateModel.GroupIds.Count == 0)
        {
            return BadRequest("Template must belong to at least one group");
        }

        var newGroupGuids = templateModel.GroupIds.Select(Guid.Parse).ToHashSet();
        var oldGroupGuids = previous.groupID.Select(Guid.Parse).ToHashSet();

        var isAllowedToAdd = newGroupGuids.All(authorizedGroupGuids.Contains);
        if (!isAllowedToAdd)
        {
            return Forbid();
        }

        var removedGroupGuids = oldGroupGuids.Except(newGroupGuids);
        var isAllowedToRemove = removedGroupGuids.All(authorizedGroupGuids.Contains);
        if (!isAllowedToRemove)
        {
            return Forbid();
        }

        var templateOwner = new TemplateOwner
        {
            templateModel = templateModel,
            groupID = templateModel.GroupIds.ToList(),
            userID = previous.userID,
            Id = response.Hits.First().Id,
            version = previous.version + 1,
            isPredefined = templateModel.IsPredefined,
            editInExpertMode = templateModel.EditInExpertMode,
            predefined = templateModel.Predefined
        };
        var memoryStream = new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(templateOwner)));
        await _minioClient.PutObjectAsync(new PutObjectArgs().WithBucket(BucketName)
                .WithObject(VersionedObjectKey(templateOwner.Id, templateOwner.version))
                .WithStreamData(memoryStream)
                .WithObjectSize(memoryStream.Length)
                .WithContentType("application/json"),
            HttpContext.RequestAborted);

        var updateResponse = await _osClient.UpdateAsync<TemplateOwner>(response.Hits.First()
                .Id,
            descriptor => descriptor.Index("templates")
                .Doc(templateOwner),
            HttpContext.RequestAborted);

        if (!updateResponse.IsValid)
        {
            return BadRequest();
        }

        return Ok();
    }

    [HttpDelete, Authorize, Route("{id}")]
    public async Task<IActionResult> Delete(
        [FromRoute] string id)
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
        var response = await SearchTemplateOwner(_osClient, userGroups, id, HttpContext.RequestAborted);
        if (!response.IsValid)
        {
            return BadRequest();
        }

        if (response.Documents.Count == 0)
        {
            return NotFound();
        }

        var foundTemplate = response.Documents.First();

        if (SensitiveLogging.Enabled)
        {
            _logger.LogDebug("Found template: {TemplateJson}", JsonSerializer.Serialize(foundTemplate));
        }

        var templateGroupGuids = foundTemplate.groupID
            .SelectMany(entry => entry.Split(',', StringSplitOptions.RemoveEmptyEntries))
            .Select(part => Guid.TryParse(part.Trim(), out var guid) ? guid : (Guid?)null)
            .Where(guid => guid.HasValue)
            .Select(guid => guid.Value)
            .ToHashSet();

        _logger.LogDebug("Template {Id} belongs to groups {GroupIds}", id, string.Join(", ", templateGroupGuids));

        var authorizedGroupGuids = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            standardPermissions: new[] { PermissionIdentifiers.WriteTemplates },
            requiredGroupPermissions: new[] { PermissionIdentifiers.ManageTemplates }
        ).ToHashSet();

        var groupsToRemove = templateGroupGuids
            .Where(g => authorizedGroupGuids.Contains(g))
            .ToHashSet();

        if (groupsToRemove.Count == 0)
        {
            return Forbid();
        }

        var canDeleteCompletely = templateGroupGuids.All(authorizedGroupGuids.Contains);

        if (canDeleteCompletely)
        {
            // The template is only hidden, because existing protocols still need it.
            foundTemplate.isDeleted = true;

            var deleteResponse = await _osClient.UpdateAsync<TemplateOwner>(response.Hits.First().Id,
                descriptor => descriptor.Index("templates").Doc(foundTemplate),
                Request.HttpContext.RequestAborted);

            if (!deleteResponse.IsValid)
            {
                return BadRequest();
            }

            return Ok();
        }
        else
        {// The template can be removed from single groups.
            var updatedTemplate = foundTemplate;
            var groupStringsToRemove = groupsToRemove.Select(g => g.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase);

            updatedTemplate.groupID = updatedTemplate.groupID
                .Select(Guid.Parse)
                .Where(g => !groupsToRemove.Contains(g))
                .Select(g => g.ToString())
                .ToList();

            updatedTemplate.templateModel.GroupIds = updatedTemplate.templateModel.GroupIds
                .Select(Guid.Parse)
                .Where(g => !groupsToRemove.Contains(g))
                .Select(g => g.ToString())
                .ToList();

            updatedTemplate.version += 1;

            var memoryStream = new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(updatedTemplate)));
            await _minioClient.PutObjectAsync(new PutObjectArgs().WithBucket(BucketName)
                    .WithObject(VersionedObjectKey(updatedTemplate.Id, updatedTemplate.version))
                    .WithStreamData(memoryStream)
                    .WithObjectSize(memoryStream.Length)
                    .WithContentType("application/json"),
                HttpContext.RequestAborted);

            var updateResponse = await _osClient.UpdateAsync<TemplateOwner>(response.Hits.First().Id,
                descriptor => descriptor.Index("templates").Doc(updatedTemplate),
                HttpContext.RequestAborted);

            if (!updateResponse.IsValid)
            {
                return BadRequest();
            }

            return Ok();
        }
    }

    public static async Task<ISearchResponse<TemplateOwner>> SearchTemplateOwner(IOpenSearchClient osClient,
        string[] userGroups, string id, CancellationToken cancellationToken)
    {
        var templateResponse = await osClient.SearchAsync<TemplateOwner>(descriptor => descriptor
                .Index("templates")
                        .Query(q => q.Bool(b => b
                            .Must(
                                m => m.Term(t => t.Field("_id").Value(id)),
                                m => m.Terms(t => t.Field("groupID.keyword").Terms(userGroups))
                            )
                            .MustNot(m => m.Regexp(r => r.Field("groupID.keyword").Value(".*_admin$")))
                        )), cancellationToken);

        return templateResponse;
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

    [HttpGet, Authorize, Route("group/{groupId:guid}")]
    public async Task<ActionResult<TemplatesForGroupDto>> getTempatesForCurrentAndRootParentGroup(IOpenSearchClient openSearchClient, // TODO: does not work for archived groups
        [FromRoute] Guid groupId)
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

        // All groups up to the highest group with EditHierarchy
        var authorizedForHierarchyGroups = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            requiredGroupPermissions: new[] { PermissionIdentifiers.EditHierarchy },
            dbContext: _dbContext,
            observeHierarchyAndAdd: true,
            pathFromGroupId: groupId,
            includeStartGroupInResult: true
        );

        _logger.LogInformation("Editable groups count={Count}, examples=[{Examples}]",
        authorizedForHierarchyGroups.Count, string.Join(", ", authorizedForHierarchyGroups.Take(10)));

        if (authorizedForHierarchyGroups.Count == 0 || !authorizedForHierarchyGroups.Contains(groupId))
            return Ok(new TemplatesForGroupDto(View: [], Evaluate: []));

        var directParentIds = await _dbContext.GroupParentChildLinks
            .AsNoTracking()
            .Where(l => l.ChildId == groupId && authorizedForHierarchyGroups.Contains(l.ParentId))
            .Select(l => l.ParentId)
            .Distinct()
            .ToListAsync(HttpContext.RequestAborted);

        if (directParentIds.Count == 0) return Ok(new TemplatesForGroupDto(View: [], Evaluate: []));



        var viewList = new HashSet<string>(StringComparer.Ordinal);
        var evaluationList = new HashSet<string>(StringComparer.Ordinal);

        var incoming = await _dbContext.GroupParentChildLinks
        .AsNoTracking()
        .Where(l => directParentIds.Contains(l.ChildId))
        .Select(l => new { l.ChildId, l.AllowedTemplateIdsToView, l.AllowedTemplateIdsToEvaluate })
        .ToListAsync(HttpContext.RequestAborted);

        foreach (var p in directParentIds) {
            foreach (var link in incoming.Where(x => x.ChildId == p)) {
                if (link.AllowedTemplateIdsToView is { Count: > 0 }) viewList.UnionWith(link.AllowedTemplateIdsToView);
                if (link.AllowedTemplateIdsToEvaluate is { Count: > 0 }) evaluationList.UnionWith(link.AllowedTemplateIdsToEvaluate);
            }
        }
        var parentIds = directParentIds.Select(p => p.ToString()).ToHashSet(StringComparer.Ordinal);

        var combinedList = viewList.Concat(evaluationList).Distinct(StringComparer.Ordinal).ToArray();

        var response = await openSearchClient.SearchAsync<TemplateOwner>(s => s
            .Index("templates")
            .Size(10_000)
            .Query(q => q.Bool(b => b
                .Should(
                sh => parentIds.Count > 0 ? sh.Terms(t => t.Field("groupID.keyword").Terms(parentIds)) : null,
                sh => combinedList.Length > 0 ? sh.Ids(i => i.Values(combinedList)) : null
            )
                .MustNot(mn => mn.Term(t => t.Field("isDeleted").Value(true)))
            )),
            HttpContext.RequestAborted);

        if (!response.IsValid)
        {
            _logger.LogError("OpenSearch request failed: {ErrorType}", response.ServerError?.Error?.Type);
            return BadRequest();
        }

        bool groupIdInTemplate(TemplateOwner template)
        {
            if (template.groupID is IEnumerable<string> many)
                return many.Any(parentIds.Contains);

            return false;
        }

        var templates = response.Hits.Select(h => { h.Source.Id = h.Id; return h.Source; }).ToList();
        var templateIds = templates.Where(groupIdInTemplate).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);

        var viewTemplates = templates
            .Where(t => templateIds.Contains(t.Id) || viewList.Contains(t.Id))
            .Select(t => new TemplateInfoDto(t.Id, t.templateModel.Name))
            .GroupBy(x => x.Id, StringComparer.Ordinal)
            .Select(g => g.First())
            .ToList();

        var evaluateTemplates = templates
            .Where(t => templateIds.Contains(t.Id) || evaluationList.Contains(t.Id))
            .Select(t => new TemplateInfoDto(t.Id, t.templateModel.Name))
            .GroupBy(x => x.Id, StringComparer.Ordinal)
            .Select(g => g.First())
            .ToList();

        return Ok(new TemplatesForGroupDto(View: viewTemplates, Evaluate: evaluateTemplates));
    }

    [HttpGet, Authorize, Route("parent/{parentId:guid}/child/{childId:guid}")]
    public async Task<ActionResult<TemplatesForGroupDto>> GetAllowedForChild(
        [FromRoute] Guid parentId,
        [FromRoute] Guid childId,
        IOpenSearchClient openSearchClient,
        CancellationToken ct)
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
        var canSeeArchived = foundUser.HasPermission<ApplicationPermission>(PermissionIdentifiers.ManageGroup); // Only admins see archived groups.
        List<Guid> path;
        if (canSeeArchived)
        {
            path = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            requiredGroupPermissions: new[] { PermissionIdentifiers.EditHierarchy },
            dbContext: _dbContext,
            includeArchivedGroups: true,
            observeHierarchyAndAdd: true,
            pathFromGroupId: childId,
            includeStartGroupInResult: true
            );
        } else
        {
            path = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            requiredGroupPermissions: new[] { PermissionIdentifiers.EditHierarchy },
            dbContext: _dbContext,
            observeHierarchyAndAdd: true,
            pathFromGroupId: childId,
            includeStartGroupInResult: true
            );
        }

        if (!path.Contains(parentId) || !path.Contains(childId)) return Forbid();

        var link = await _dbContext.GroupParentChildLinks
            .AsNoTracking()
            .SingleOrDefaultAsync(l => l.ParentId == parentId && l.ChildId == childId, ct);

        var viewIds = (link?.AllowedTemplateIdsToView     ?? new()).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal).ToList();
        var evalIds = (link?.AllowedTemplateIdsToEvaluate ?? new()).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal).ToList();
        var allIds  = viewIds.Concat(evalIds).Distinct(StringComparer.Ordinal).ToList();

        var nameMap = new Dictionary<string,string>(StringComparer.Ordinal);
        if (allIds.Count > 0)
        {
            var resp = await openSearchClient.SearchAsync<TemplateOwner>(s => s
                .Index("templates").Size(allIds.Count)
                .Query(q => q.Bool(b => b
                    .Must(m => m.Ids(c => c.Values(allIds)))
                    .MustNot(mn => mn.Term(t => t.Field("isDeleted").Value(true)))
                )), ct);
            if (resp.IsValid)
            {
                foreach (var h in resp.Hits)
                {
                    h.Source.Id = h.Id;
                    var name = h.Source.templateModel.Name;
                    nameMap[h.Id] = name ?? string.Empty;
                }
            }
        }

        TemplateInfoDto Map(string id) => new(id, nameMap.TryGetValue(id, out var nm) ? nm : string.Empty);

        return Ok(new TemplatesForGroupDto(
            View: viewIds.Select(Map).ToList(),
            Evaluate: evalIds.Select(Map).ToList()
        ));
    }

    public sealed record ModifyAllowedListDTO(
        string templateId,
        string list,    // "view" or "evaluate"
        string action,  // "add" or "remove"
        string? scope = null // "single" (default) or "branch"
    );

    [HttpPut, Authorize, Route("parent/{parentId:guid}/child/{childId:guid}")]
    public async Task<ActionResult<ICollection<TemplateOwner>>> PutAllowedTempatesForChildGroup(IOpenSearchClient openSearchClient,
        [FromRoute] Guid childId, Guid parentId, [FromBody] ModifyAllowedListDTO body, CancellationToken ct)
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

        var canSeeArchived = foundUser.HasPermission<ApplicationPermission>(PermissionIdentifiers.ManageGroup); // Only admins see archived groups.
        List<Guid> path;
        if (canSeeArchived)
        {
            path = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            requiredGroupPermissions: new[] { PermissionIdentifiers.EditHierarchy },
            dbContext: _dbContext,
            includeArchivedGroups: true,
            observeHierarchyAndAdd: true,
            pathFromGroupId: childId,
            includeStartGroupInResult: true
            );
        }
        else
        {
            path = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            requiredGroupPermissions: new[] { PermissionIdentifiers.EditHierarchy },
            dbContext: _dbContext,
            observeHierarchyAndAdd: true,
            pathFromGroupId: childId,
            includeStartGroupInResult: true
            );
        }

        _logger.LogInformation("Editable groups count={Count}, examples=[{Examples}]",
        path.Count, string.Join(", ", path.Take(10)));

        if (path.Count == 0 || !path.Contains(childId) || !path.Contains(parentId))
        {
            return Forbid();
        }

        var templateId = (body.templateId ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(templateId))
            return BadRequest();
        var list = (body.list ?? "").Trim().ToLowerInvariant();
        if (list is not ("view" or "evaluate"))
            return BadRequest();
        var action = (body.action ?? "").Trim().ToLowerInvariant();
        if (action is not ("add" or "remove"))
            return BadRequest();
        var rawScope = (body.scope ?? "").Trim().ToLowerInvariant();
        if (rawScope is not ("" or "single" or "branch"))
            return BadRequest();

        // Without a scope, "remove" applies to all subgroups and "add" only to this group.
        var scope = rawScope.Length > 0
            ? rawScope
            : (string.Equals(action, "remove", StringComparison.Ordinal) ? "branch" : "single");

        var edge = await _dbContext.GroupParentChildLinks
            .SingleOrDefaultAsync(l => l.ParentId == parentId && l.ChildId == childId, ct);

        if (edge is null)
            return BadRequest();

        List<string> Target(GroupParentChildLink e) =>
            string.Equals(list, "view", StringComparison.Ordinal)
                ? e.AllowedTemplateIdsToView!
                : e.AllowedTemplateIdsToEvaluate!;

        // "branch" also changes all links below the group. EditHierarchy applies to all subgroups, so no further
        // check is needed.
        List<GroupParentChildLink> edgesToModify;
        if (string.Equals(scope, "branch", StringComparison.Ordinal))
        {
            var descendantEdges = await GroupAccessHelper.GetDescendantParentChildLinks(_dbContext, childId, false, ct);
            var descendantIds = descendantEdges.Select(e => e.ChildId).Distinct().ToList();

            edgesToModify = await _dbContext.GroupParentChildLinks
                .Where(l => descendantIds.Contains(l.ChildId))
                .ToListAsync(ct);
            edgesToModify.Insert(0, edge);
        }
        else
        {
            edgesToModify = new List<GroupParentChildLink> { edge };
        }

        foreach (var e in edgesToModify)
        {
            var t = Target(e);
            if (string.Equals(action, "add", StringComparison.Ordinal))
            {
                if (!t.Contains(templateId, StringComparer.Ordinal))
                    t.Add(templateId);
            }
            else
            {
                t.RemoveAll(x => string.Equals(x, templateId, StringComparison.Ordinal));
            }
        }

        await _dbContext.SaveChangesAsync(ct);

        ChildLinkDTO ToDto(GroupParentChildLink e) => new(
            ChildId: e.ChildId,
            AllowedTemplateIdsToView: e.AllowedTemplateIdsToView!.Distinct(StringComparer.Ordinal).ToArray(),
            AllowedTemplateIdsToEvaluate: e.AllowedTemplateIdsToEvaluate!.Distinct(StringComparer.Ordinal).ToArray()
        );

        if (string.Equals(rawScope, "branch", StringComparison.Ordinal))
        {
            return Ok(edgesToModify.Select(ToDto).ToList());
        }

        return Ok(ToDto(edge));
    }

    public sealed record TemplateGroupInfo(string Id, string Name);

    public sealed class TemplateOwnerWithGroups
    {
        public string Id { get; init; } = string.Empty;
        public TemplateModel templateModel { get; init; } = default!;
        public string userID { get; init; } = string.Empty;
        public ICollection<string> groupID { get; init; } = new List<string>();
        public int version { get; init; }

        [JsonPropertyName("ownerGroups")]
        public List<TemplateGroupInfo> OwnerGroups { get; init; } = new();
    }

    // "Search" also returns the options and whether free text is allowed.
    public enum FieldVersionsPurpose
    {
        Analysis,
        Search
    }

    public sealed record FieldAllVersionsDto(
        string Id,
        string Name,
        string Type,
        bool ActiveInCurrentVersion,
        int FirstSeenVersion,
        int LastSeenVersion,
        List<string>? Options = null,
        bool? OwnText = null);
}
