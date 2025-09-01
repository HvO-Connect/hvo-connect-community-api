//TODO: PAGINATION temporary deactivated!!!
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using API.Data;
using API.Queries;
using API.Validator;
using Asp.Versioning;
using HVO.Domain;
using HVO.Domain.Data;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Minio;
using Minio.DataModel.Args;
using OpenSearch.Client;

namespace API.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/template"), Authorize]
public class TemplateController : ControllerBase
{
    private readonly ILogger<TemplateController> _logger;
    private readonly IMinioClient _minioClient;
    private readonly IOpenSearchClient _osClient;
    private const string BucketName = "templates";
    private readonly IMediator _mediator;
    private readonly ApplicationDbContext _dbContext;

    public TemplateController(ILogger<TemplateController> logger, IMinioClient minioClient, IOpenSearchClient osClient,
        ApplicationDbContext dbContext, IMediator mediator)
    {
        _logger = logger;
        _minioClient = minioClient;
        _osClient = osClient;
        _dbContext = dbContext;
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
            await _minioClient.MakeBucketAsync(makeBucketArgs);
            var setVersioningArgs = new SetVersioningArgs().WithBucket(BucketName)
                .WithVersioningEnabled();
            await _minioClient.SetVersioningAsync(setVersioningArgs);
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
            version = 0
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
                .WithObject(response.Id)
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

    [HttpGet, Authorize, Route("")]
    public async Task<ActionResult<ICollection<TemplateOwner>>> Get(IOpenSearchClient openSearchClient,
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
            requiredGroupPermissions: new[] { PermissionIdentifiers.ReadTemplates }
        ).Select(g => g.ToString()).ToList();

        if (!authorizedGroupIds.Any())
        {
            return Ok(new List<TemplateOwner>());
        }

        var response = await openSearchClient.SearchAsync<TemplateOwner>(descriptor => descriptor
                .Index("templates")
                .Size(10_000)
                .Query(q => q
                        .Terms(t => t
                            .Field("groupID.keyword")
                            .Terms(authorizedGroupIds)))
                    , HttpContext.RequestAborted);

        if (!response.IsValid)
        {
            return BadRequest(response.ServerError);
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

    [HttpGet, Authorize, Route("statistics")]
        public async Task<ActionResult<ICollection<TemplateOwner>>> GetAllTemplatesForStatistics(IOpenSearchClient openSearchClient,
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
                        .Query(q => q.MatchAll()), HttpContext.RequestAborted);

                    if (!response.IsValid)
                        return BadRequest(response.ServerError);

                    if (response.Documents.Count == 0)
                        return NotFound();

                    var result = response.Hits.Select(hit =>
                    {
                        var doc = hit.Source;
                        doc.Id = hit.Id;
                        return doc;
                    });

                    return Ok(result);
                }

            var authorizedGroupIds = GroupAccessHelper.GetAuthorizedGroupIds(
                    foundUser,
                    requiredGroupPermissions: new[] { PermissionIdentifiers.ReadStatistics }
                ).Select(g => g.ToString()).ToList();

                if (!authorizedGroupIds.Any())
                    return Forbid();

                var groupScopedResponse = await openSearchClient.SearchAsync<TemplateOwner>(descriptor => descriptor
                    .Index("templates")
                    .Size(10_000)
                    .Query(q => q
                        .Terms(t => t
                            .Field("groupID.keyword")
                            .Terms(authorizedGroupIds))),
                    HttpContext.RequestAborted);

                if (!groupScopedResponse.IsValid)
                    return BadRequest(groupScopedResponse.ServerError);

                if (groupScopedResponse.Documents.Count == 0)
                    return NotFound();

                var scopedResults = groupScopedResponse.Hits.Select(hit =>
                {
                    var doc = hit.Source;
                    doc.Id = hit.Id;
                    return doc;
                });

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
                requiredGroupPermissions: new[] { PermissionIdentifiers.WriteTemplates }
            ).Select(g => g.ToString()).ToList();

            if (!authorizedGroupIds.Any())
            {
                return Ok(new List<TemplateOwner>());
            }

            var response = await openSearchClient.SearchAsync<TemplateOwner>(descriptor => descriptor
                    .Index("templates")
                    .Size(10_000)
                    .Query(q => q
                            .Terms(t => t
                                .Field("groupID.keyword")
                                .Terms(authorizedGroupIds)))
                        , HttpContext.RequestAborted);

            if (!response.IsValid)
            {
                return BadRequest(response.ServerError);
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
        var userGroups = foundUser.GroupRoles.Select(x => x.Group.Id.ToString()).ToArray();
        var response = await SearchTemplateOwner(openSearchClient, userGroups, id, HttpContext.RequestAborted);

        if (!response.IsValid)
        {
            return BadRequest("Invalid Request");
        }

        if (response.Documents.Count == 0)
        {
            return NotFound("Document could not be found");
        }

        var hit = response.Hits.First();
        var template = hit.Source;
        template.Id = hit.Id;

        var isOwner = string.Equals(template.userID, foundUser.Id.ToString(), StringComparison.Ordinal);

        if (isOwner)
        {
            return Ok(new List<TemplateOwner> { template });
        }

        var groupGuids = template.groupID.Select(Guid.Parse).ToList();
        var authorizedGroupIds = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            requiredGroupPermissions: new[] { PermissionIdentifiers.ReadTemplates }
        );

        var hasAccess = groupGuids.Any(g => authorizedGroupIds.Contains(g));

        if (!hasAccess && !isOwner)
        {
            return Forbid();
        }

        return Ok(new List<TemplateOwner> { template });
    }

    [HttpGet, Authorize, Route("{id}/{templateVersion:int}")]
    public async Task<ActionResult<ICollection<TemplateOwner>>> Get(
        [FromRoute] string id, [FromRoute] int templateVersion)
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

        var response = await GetTemplateFromOs(userGroups, id,
            templateVersion, HttpContext.RequestAborted);

        if (response == null || response.version != templateVersion)
        {
            return NotFound("Document could not be found");
        }

        var isOwner = string.Equals(response.userID, foundUser.Id.ToString(), StringComparison.Ordinal);

            if (!isOwner)
            {
                var groupGuids = response.groupID.Select(Guid.Parse).ToList();
                var authorizedGroupIds = GroupAccessHelper.GetAuthorizedGroupIds(
                    foundUser,
                    requiredGroupPermissions: new[] { PermissionIdentifiers.ReadTemplates }
                );

                var hasAccess = groupGuids.Any(g => authorizedGroupIds.Contains(g));

                if (!hasAccess)
                {
                    return Forbid();
                }
            }

        return Ok(new List<TemplateOwner> { response });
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

        var valid = new TemplateValidator().ValidateTemplateModel(templateModel);
        if (!valid)
        {
            return BadRequest("Template is invalid");
        }

        var newGroupGuids = templateModel.GroupIds.Select(Guid.Parse).ToHashSet();
        var oldGroupGuids = response.Documents.First().groupID.Select(Guid.Parse).ToHashSet();

        var authorizedGroupGuids = GroupAccessHelper.GetAuthorizedGroupIds(
            foundUser,
            requiredGroupPermissions: new[] { PermissionIdentifiers.WriteTemplates }
        ).ToHashSet();

        var isAllowedToAdd = newGroupGuids.All(g => authorizedGroupGuids.Contains(g));
        if (!isAllowedToAdd)
        {
            return Forbid();
        }

        var removedGroupGuids = oldGroupGuids.Except(newGroupGuids);
        var isAllowedToRemove = removedGroupGuids.All(g => authorizedGroupGuids.Contains(g));
        if (!isAllowedToRemove)
        {
            return Forbid();
        }

        var previous = response.Documents.First();

        var templateOwner = new TemplateOwner
        {
            templateModel = templateModel,
            groupID = templateModel.GroupIds.ToList(),
            userID = previous.userID,
            Id = response.Hits.First().Id,
            version = previous.version + 1
        };
        var memoryStream = new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(templateOwner)));
        await _minioClient.PutObjectAsync(new PutObjectArgs().WithBucket(BucketName)
                .WithObject(templateOwner.Id)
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
    public async Task<IActionResult> Put(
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

        var templateGroupGuids = foundTemplate.groupID
            .SelectMany(entry => entry.Split(',', StringSplitOptions.RemoveEmptyEntries))
            .Select(part => Guid.TryParse(part.Trim(), out var guid) ? guid : (Guid?)null)
            .Where(guid => guid.HasValue)
            .Select(guid => guid.Value)
            .ToHashSet();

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

        var canDeleteCompletely = templateGroupGuids.All(g => authorizedGroupGuids.Contains(g));

        if (canDeleteCompletely)
        {
            // delete whole template
            var deleteResponse = await _osClient.DeleteAsync(
                    new DeleteRequest(response.Hits.First().Index, response.Hits.First().Id),
                    Request.HttpContext.RequestAborted);

            if (deleteResponse?.IsValid == false)
            {
                return BadRequest();
            }

            return Ok();
        }
        else
        {// only able to delete parts of all groups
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
                    .WithObject(updatedTemplate.Id)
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
        var templateResponse =
            await TemplateController.SearchTemplateOwner(_osClient, userGroups, id, cancellationToken);
        if (!templateResponse.IsValid)
        {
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
}
