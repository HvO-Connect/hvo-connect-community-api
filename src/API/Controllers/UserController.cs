using System.Security.Claims;
using API.Data;
using API.Data.Mappers.GroupMapperDTOs;
using API.Filters;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace API.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/user"), Authorize]
[EncryptedRequest(Required = true)]
public class UserController : ControllerBase
{
    private readonly ILogger<UserController> _logger;
    private readonly ApplicationDbContext _dbContext;
    private readonly Data.Mappers.GroupMapper _groupMapper = new();

    public UserController(ILogger<UserController> logger, ApplicationDbContext dbContext)
    {
        _logger = logger;
        _dbContext = dbContext;
    }

    [HttpGet, Route(""), Authorize]
    public async Task<Results<Ok<UserEntity>, NotFound<string>, ProblemHttpResult, BadRequest>> Get()
    {
        try
        {
            // The id of the user at the login server ("sub")
            var subjectGuid = this.User.FindFirst(ClaimTypes.NameIdentifier)
                ?.Value;

            if (subjectGuid is null)
            {
                return TypedResults.Problem("Incorrect IdP-Configuration.", statusCode: 500);
            }

            var userIdIsValidGuid = Guid.TryParse(subjectGuid, out var userId);

            if (!userIdIsValidGuid)
                return TypedResults.Problem("Incorrect IdP-Configuration.", statusCode: 500);

            var foundUser = await _dbContext.UserEntities.FirstOrDefaultAsync(x => x.Id == userId,
                cancellationToken: HttpContext.RequestAborted);

            if (foundUser is null)
            {
                return TypedResults.NotFound("User not found");
            }

            return TypedResults.Ok(foundUser);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Error while getting user");
            return TypedResults.BadRequest();
        }
    }

    [HttpGet("permissions/{groupID:guid}"), Authorize]
    public async Task<Results<Ok<IEnumerable<string>>, UnauthorizedHttpResult>> GetPermissionsForGroup(Guid groupID)
    {
        var userId = HttpContext.GetLoggedInUserId(dbContext: _dbContext);
        var entity = await _dbContext.UserEntities.Cast<IEntity>()
            .Include(entity => entity.GroupRoles)
            .ThenInclude(groupRole => groupRole.Group)
            .Include(entity => entity.GroupRoles)
            .ThenInclude(groupRole => groupRole.Permissions)
            .Include(userEntity => ((UserEntity)userEntity).MemberOfGroupEntities)
            .ThenInclude(groupEntity => ((GroupEntity)groupEntity).Members)
            .FirstOrDefaultAsync(user => user.Id == userId, cancellationToken: HttpContext.RequestAborted);
        if (entity is null)
        {
            _logger.LogInformation("Entity not found retry with group entities");
            entity = await _dbContext.GroupEntities.Cast<IEntity>()
                .Include(entity => entity.GroupRoles)
                .ThenInclude(groupRole => groupRole.Group)
                .Include(entity => entity.GroupRoles)
                .ThenInclude(groupRole => groupRole.Permissions)
                .FirstOrDefaultAsync(user => user.Id == userId, cancellationToken: HttpContext.RequestAborted);
        }

        if (entity == null)
        {
            _logger.LogInformation("Entity not found");
            return TypedResults.Unauthorized();
        }

        var isGroupAccessible = entity.GroupRoles
            .Any(groupRole => groupRole.Group.UserOwnerId == userId)
                                || entity.GroupRoles
            .Any(group => group.Id == groupID);

        var isInGroup = await _dbContext.Groups.Where(group => group.Id == groupID)
            .AnyAsync(group =>
                group.Roles.Any(role => role.RoleUserMembers.Any(roleUserMember => roleUserMember.Id == userId)) || group.UserOwnerId == userId);
        _logger.LogInformation("User access to group is {IsGroupAccessible}", isGroupAccessible);
        if (!isInGroup)
        {
            isInGroup = await _dbContext.Groups.Where(group => group.Id == groupID)
                .AnyAsync(group =>
                    group.Roles.Any(role => role.RoleGroupMembers.Any(roleGroupMembers => roleGroupMembers.Members.Any(roleUserMember => roleUserMember.Id == userId))) || group.UserOwnerId == userId);
        }
        _logger.LogInformation("User is member of {Count} groups", entity.GroupRoles.DistinctBy(x => x.GroupId).Count());
        if (entity is UserEntity userEntity)
        {
            _logger.LogInformation("Entity is a user");
            isGroupAccessible = isGroupAccessible || isInGroup;
            _logger.LogInformation("User access to group is {IsGroupAccessible} based on being a member of group entity", isGroupAccessible);
        }
        if (!isGroupAccessible)
        {
            _logger.LogInformation("User is not a member of the group");
            return TypedResults.Unauthorized();
        }

        return TypedResults.Ok(entity.GetAllPermissions<GroupPermission>(groupID)
            .Select(x => x.Identifier));
    }

    [HttpGet("permissions"), Authorize]
    public async Task<Results<Ok<IEnumerable<string>>, UnauthorizedHttpResult>> GetPermissionsForSystem(Guid groupID)
    {
        var userId = HttpContext.GetLoggedInUserId(dbContext: _dbContext);

        var appRoles = await _dbContext.ApplicationRoles
            .Include(x => x.Permissions)
            .Include(x => x.RoleUserMembers)
            .Include(x => x.RoleGroupMembers)
            .Where(x => x.RoleUserMembers.Any(y => y.Id == userId) ||
                        x.RoleGroupMembers.Any(y => y.Id == userId))
            .ToListAsync(cancellationToken: HttpContext.RequestAborted);
        return TypedResults.Ok(appRoles.GetAllPermissions()
            .Select(x => x.Identifier));
    }

    [HttpGet, Route("groups"), Authorize]
    public async Task<Results<Ok<IEnumerable<GroupDTO>>, ProblemHttpResult>> ListAllGroups([FromQuery] int page = 0)
    {
        var user = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!user.IsSuccessful)
        {
            return TypedResults.Problem("Incorrect IdP-Configuration.", statusCode: 500);
        }
        var loggedInUser = user.Value;
        var groups = await _dbContext.Groups.OrderBy(group => group.Id)
            .Where(group =>
                        group.Roles.Any(role =>
                            role.RoleUserMembers.Any(member => member.Id == loggedInUser.Id) ||
                            role.RoleGroupMembers.Any(groupEntity => groupEntity.Id == loggedInUser.Id)
                        ) ||
                        group.GroupEntityMembers.Any(groupEntity => groupEntity.Id == loggedInUser.Id)
                    )
                    .OrderBy(group => group.Id)
                    .Skip(100 * page)
                    .Take(100)
                    .Select(g => _groupMapper.GroupToGroupDTO(g))
                    .ToListAsync(cancellationToken: HttpContext.RequestAborted);

        return TypedResults.Ok(groups.AsEnumerable());
    }
}
