using API.Authorization;
using API.Controllers.RequestTypes;
using API.Data;
using API.Data.Mappers.GroupMapperDTOs;
using Asp.Versioning;
using HVO.Domain.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace API.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/group")]
public class GroupController : ControllerBase
{
    private readonly ILogger<ProtocolController> _logger;
    private readonly ApplicationDbContext _dbContext;
    private readonly Data.Mappers.GroupMapper _groupMapper = new();

    public GroupController(ILogger<ProtocolController> logger, ApplicationDbContext dbContext)
    {
        _logger = logger;
        _dbContext = dbContext;
    }

    [HttpGet, Route("{groupID:guid}")]
    public async Task<Results<Ok<GroupDTO>, NotFound<string>, ForbidHttpResult>> GetGroup(Guid groupID)
    {
        var getLoggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
            if (!getLoggedInUserResult.IsSuccessful)
                return TypedResults.Forbid();

        var user = getLoggedInUserResult.Value;

        var authorizedGroups = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            includeSelfMembership: true
        );

        if (!authorizedGroups.Contains(groupID))
                return TypedResults.Forbid();

        var foundGroup = await _dbContext.Groups
            .Include(group => group.Roles)
            .ThenInclude(role => role.Permissions)
            .Include(group => group.Roles)
            .ThenInclude(role => role.RoleGroupMembers)
            .Include(group => group.Roles)
            .ThenInclude(role => role.RoleUserMembers)
            .AsSplitQuery()
            .FirstOrDefaultAsync(
                group => group.Id == groupID,
                cancellationToken: HttpContext.RequestAborted);

        if (foundGroup is null)
        {
            return TypedResults.NotFound("Group not found");
        }

        return TypedResults.Ok(_groupMapper.GroupToGroupDTO(foundGroup));
    }

    [HttpGet, Route("{groupID:guid}/roles"), Authorize]
    public async Task<Results<Ok<IEnumerable<RoleDTO>>, NotFound<string>, ForbidHttpResult>> GetGroupRoles(Guid groupID)
    {
        var getLoggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!getLoggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = getLoggedInUserResult.Value;

        var authorizedGroups = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            _dbContext,
            requiredGroupPermissions: new[] { PermissionIdentifiers.ManageGroup },
            ignoreGroupMembership: true
        );

        if (!authorizedGroups.Contains(groupID))
            return TypedResults.Forbid();

        var foundGroup = await _dbContext.Groups
            .Include(group => group.Roles)
            .ThenInclude(role => role.Permissions)
            .Include(group => group.Roles)
            .ThenInclude(role => role.RoleGroupMembers)
            .Include(group => group.Roles)
            .ThenInclude(role => role.RoleUserMembers)
            .FirstOrDefaultAsync(
                group => group.Id == groupID,
                cancellationToken: HttpContext.RequestAborted);

        if (foundGroup is null)
        {
            return TypedResults.NotFound("Group not found");
        }

        return TypedResults.Ok(_groupMapper.GroupToRoleDTO(foundGroup));
    }

    [HttpDelete, Route("{groupID:guid}/roles/{roleId:guid}/members"), Authorize]
    public async Task<Results<ProblemHttpResult, NotFound<string>, BadRequest, UnauthorizedHttpResult, ForbidHttpResult, Ok<GroupDTO>>>
        RemoveMultipleUsers([FromRoute] Guid groupID, [FromBody] ICollection<Guid> userIds, Guid roleId)
    {
        if (userIds.Count == 0 || groupID == Guid.Empty)
            return TypedResults.BadRequest();

        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
                    if (!loggedInUserResult.IsSuccessful)
                        return TypedResults.Forbid();

        var user = loggedInUserResult.Value;

        var authorizedGroups = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            _dbContext,
            requiredGroupPermissions: new[] { PermissionIdentifiers.ManageGroup },
            ignoreGroupMembership: true
        );

        if (!authorizedGroups.Contains(groupID))
            return TypedResults.Forbid();

        userIds = userIds.Where(x => x != Guid.Empty)
            .ToList();

        var foundRole = await _dbContext.GroupRoles
            .Include(role => role.RoleGroupMembers)
            .Include(role => role.RoleUserMembers)
            .Include(role => role.Group)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.GroupId == groupID && x.Id == roleId,
                cancellationToken: HttpContext.RequestAborted);

        if (foundRole is null)
        {
            return TypedResults.NotFound("Group not found");
        }

        var foundGroup = await _dbContext.Groups
            .Include(group => group.GroupEntityMembers)
            .Include(group => group.UserMembers)
            .Include(group => group.Roles)
            .ThenInclude(role => role.Permissions)
            .Include(group => group.Roles)
            .ThenInclude(role => role.RoleGroupMembers)
            .Include(group => group.Roles)
            .ThenInclude(role => role.RoleUserMembers)
            .AsSplitQuery()
            .FirstOrDefaultAsync(
                group => group.Id == groupID,
                cancellationToken: HttpContext.RequestAborted);

        if (foundGroup is null)
        {
            return TypedResults.NotFound("Group not found");
        }

        foreach (var entityId in userIds)
        {
            var entity = await _dbContext.UserEntities.Cast<IEntity>().FirstOrDefaultAsync(x => x.Id == entityId,
                cancellationToken: HttpContext.RequestAborted);
            if (entity is null)
            {
                entity = await _dbContext.GroupEntities.Cast<IEntity>()
                    .FirstOrDefaultAsync(x => x.Id == entityId,
                        cancellationToken: HttpContext.RequestAborted);
            }
            if (entity != null)
            {
                switch (entity)
                {
                    case UserEntity userEntity:
                    {
                        foundRole.RoleUserMembers.Remove(userEntity);
                        break;
                    }
                    case GroupEntity groupEntity:
                    {
                        foundRole.RoleGroupMembers.Remove(groupEntity);
                        break;
                    }
                }
            }
        }

        var trackedEntity = _dbContext.Update(foundRole);
        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);
        return TypedResults.Ok(_groupMapper.GroupToGroupDTO(trackedEntity.Entity.Group));
    }

    [HttpPost, Route("{groupID:guid}/roles/{roleId:guid}/members"), Authorize]
    public async Task<Results<ProblemHttpResult, NotFound<string>, BadRequest, UnauthorizedHttpResult, ForbidHttpResult, Ok<GroupDTO>>>
        AddMultipleUsers([FromRoute] Guid groupID, [FromBody] ICollection<Guid> userIds, [FromRoute] Guid roleId)
    {
        if (userIds.Count == 0 || groupID == Guid.Empty)
            return TypedResults.BadRequest();

        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
            if (!loggedInUserResult.IsSuccessful)
                return TypedResults.Forbid();

        var user = loggedInUserResult.Value;

        var authorizedGroups = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            _dbContext,
            requiredGroupPermissions: new[] { PermissionIdentifiers.ManageGroup },
            ignoreGroupMembership: true
        );

        if (!authorizedGroups.Contains(groupID))
            return TypedResults.Forbid();

        userIds = userIds.Where(x => x != Guid.Empty)
                    .ToList();

        var foundRole = await _dbContext.GroupRoles
            .Include(role => role.RoleUserMembers)
            .Include(role => role.RoleGroupMembers)
            .Include(role => role.Group)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.GroupId == groupID && x.Id == roleId,
                cancellationToken: HttpContext.RequestAborted);

        if (foundRole is null)
        {
            return TypedResults.NotFound("Group not found");
        }

        var foundGroup = await _dbContext.Groups
            .Include(group => group.GroupEntityMembers)
            .Include(group => group.UserMembers)
            .Include(group => group.Roles)
            .ThenInclude(role => role.Permissions)
            .Include(group => group.Roles)
            .ThenInclude(role => role.RoleUserMembers)
            .Include(group => group.Roles)
            .ThenInclude(role => role.RoleGroupMembers)
            .AsSplitQuery()
            .FirstOrDefaultAsync(
                group => group.Id == groupID,
                cancellationToken: HttpContext.RequestAborted);

        if (foundGroup is null)
        {
            return TypedResults.NotFound("Group not found");
        }

        foreach (var entityId in userIds)
        {
            var entity = await _dbContext.UserEntities.Cast<IEntity>().FirstOrDefaultAsync(x => x.Id == entityId,
                cancellationToken: HttpContext.RequestAborted);
            if (entity is null)
            {
                entity = await _dbContext.GroupEntities.Cast<IEntity>()
                    .FirstOrDefaultAsync(x => x.Id == entityId,
                    cancellationToken: HttpContext.RequestAborted);
            }
            if (entity != null)
            {
                switch (entity)
                {
                    case UserEntity userEntity:
                    {
                        foundRole.RoleUserMembers.Add(userEntity);
                        break;
                    }
                    case GroupEntity groupEntity:
                    {
                        foundRole.RoleGroupMembers.Add(groupEntity);
                        break;
                    }
                }
            }
        }

        var trackedEntity = _dbContext.Update(foundRole);
        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);
        return TypedResults.Ok(_groupMapper.GroupToGroupDTO(trackedEntity.Entity.Group));
    }

    [HttpPut, Route("{groupID:guid}/roles"), Authorize]
    public async Task<Results<ProblemHttpResult, NotFound<string>, BadRequest, UnauthorizedHttpResult, ForbidHttpResult, Ok<GroupDTO>>>
        UpdateMultipleGroupRoles([FromRoute] Guid groupID, [FromBody] ICollection<UpdateRoleModel> roleModels)
    {
        if (roleModels.Count == 0 || groupID == Guid.Empty)
            return TypedResults.BadRequest();

        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = loggedInUserResult.Value;

        var authorizedGroups = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            _dbContext,
            requiredGroupPermissions: new[] { PermissionIdentifiers.ManageGroup },
            ignoreGroupMembership: true
        );

        if (!authorizedGroups.Contains(groupID))
            return TypedResults.Forbid();

        foreach (var roleDTO in roleModels.ToList()
                     .Where(roleDTO => roleDTO.Name.Length == 0))
        {
            _logger.LogInformation("Role is invalid");
            roleModels.Remove(roleDTO);
        }


        var foundGroup = await _dbContext.Groups
            .Include(group => group.GroupEntityMembers)
            .Include(group => group.UserMembers)
            .Include(group => group.Roles)
            .ThenInclude(role => role.Permissions)
            .Include(group => group.Roles)
            .ThenInclude(role => role.RoleUserMembers)
            .Include(group => group.Roles)
            .ThenInclude(role => role.RoleGroupMembers)
            .AsSplitQuery()
            .FirstOrDefaultAsync(
                group => group.Id == groupID,
                cancellationToken: HttpContext.RequestAborted);

        if (foundGroup is null)
        {
            return TypedResults.NotFound("Group not found");
        }

        foreach (var roleModel in roleModels)
        {
            for (var i = 0; i < foundGroup.Roles.Count; i++)
            {
                var groupRole = foundGroup.Roles.ElementAt(i);
                if (roleModel.Id != groupRole.Id)
                {
                    continue;
                }

                groupRole.UpdateRoleByDTO(roleModel);
            }
        }

        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);
        return TypedResults.Ok(_groupMapper.GroupToGroupDTO(foundGroup));
    }

    [HttpDelete, Route("{groupID:guid}/roles"), Authorize]
    public async Task<Results<ProblemHttpResult, NotFound<string>, BadRequest, UnauthorizedHttpResult, ForbidHttpResult, Ok>>
        DeleteMultipleGroupRoles([FromRoute] Guid groupID, [FromBody] ICollection<Guid> roleIds)
    {
        if (roleIds.Count == 0 || groupID == Guid.Empty)
            return TypedResults.BadRequest();

        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
                if (!loggedInUserResult.IsSuccessful)
                    return TypedResults.Forbid();

        var user = loggedInUserResult.Value;

        var authorizedGroups = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            _dbContext,
            requiredGroupPermissions: new[] { PermissionIdentifiers.DeleteRole },
            ignoreGroupMembership: true
        );

        if (!authorizedGroups.Contains(groupID))
            return TypedResults.Forbid();

        var foundGroup = await _dbContext.Groups
            .Include(group => group.GroupEntityMembers)
            .Include(group => group.UserMembers)
            .Include(group => group.Roles)
            .AsSplitQuery()
            .FirstOrDefaultAsync(
                group => group.Id == groupID,
                cancellationToken: HttpContext.RequestAborted);

        if (foundGroup is null)
        {
            return TypedResults.NotFound("Group not found");
        }

        foreach (var roleID in roleIds)
        {
            foreach (var groupRole in foundGroup.Roles)
            {
                if (roleID == groupRole.Id)
                {
                    _dbContext.Remove(groupRole);
                }
            }
        }

        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);
        return TypedResults.Ok();
    }

    [HttpPost, Route("{groupID:guid}/roles"), Authorize]
    public async Task<Results<ProblemHttpResult, NotFound<string>, BadRequest, UnauthorizedHttpResult, ForbidHttpResult, Ok<IEnumerable<RoleDTO>>>>
        CreateMultipleGroupRoles([FromRoute] Guid groupID,
            [FromBody] ICollection<CreateRoleModel> createRoleModels)
    {
        if (createRoleModels.Count == 0 || groupID == Guid.Empty)
            return TypedResults.BadRequest();

        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = loggedInUserResult.Value;
        var authorizedGroups = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            _dbContext,
            requiredGroupPermissions: new[] { PermissionIdentifiers.ManageGroup },
            ignoreGroupMembership: true
        );

        if (!authorizedGroups.Contains(groupID))
            return TypedResults.Forbid();


        _logger.LogInformation("Creating roles '{role}' for  group {groupID}",
            string.Join(", ", createRoleModels.Select(x => x.Name)), groupID);

        foreach (var roleDTO in createRoleModels.ToList()
                     .Where(roleDTO => roleDTO.Name.Length == 0))
        {
            _logger.LogInformation("Role is invalid");
            createRoleModels.Remove(roleDTO);
        }

        _logger.LogInformation("Getting group");
        var foundGroup = await _dbContext.Groups
            .Include(x => x.Roles)
            .ThenInclude(x => x.Permissions)
            .Include(group => group.GroupEntityMembers)
            .Include(group => group.UserMembers)
            .AsSplitQuery()
            .FirstOrDefaultAsync(
                group => group.Id == groupID,
                cancellationToken: HttpContext.RequestAborted);

        if (foundGroup is null)
        {
            return TypedResults.NotFound("Group not found");
        }

        _logger.LogInformation("Adding roles");
        var newGroupRoles = new List<GroupRole>();
        foreach (var roleModel in createRoleModels)
        {
            newGroupRoles.Add(new GroupRole
            {
                Name = roleModel.Name,
                Permissions = roleModel.PermissionsIdentifiers.Select(x => new GroupPermission(x))
                    .ToList(),
                Group = foundGroup,
            });
            _logger.LogInformation(
                "Adding {PermissionsIdentifiersLength} permissions to role {RoleModelName}", roleModel.PermissionsIdentifiers.Length, roleModel.Name);
        }

        newGroupRoles.ForEach(foundGroup.Roles.Add);
        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);

        return TypedResults.Ok(newGroupRoles.Select(_groupMapper.RoleToDTO));
    }

    [HttpGet, Route("{groupID:guid}/members"), Authorize]
    public async Task<Results<Ok<IEnumerable<MemberDTO>>, NotFound<string>, ForbidHttpResult>> GetGroupMembers(Guid groupID,
        [FromQuery] int page = 0)
    {
        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = loggedInUserResult.Value;
        var authorizedGroups = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            includeSelfMembership: true
        );

        if (!authorizedGroups.Contains(groupID))
            return TypedResults.Forbid();


        var foundGroup = await _dbContext.Groups
            .Include(group => group.UserEntityOwner)
            .Include(group => group.GroupEntityOwner)
            .ThenInclude(groupUser => groupUser.Members)

            .FirstOrDefaultAsync(group => group.Id == groupID,
                cancellationToken: HttpContext.RequestAborted);

        if (foundGroup is null)
        {
            return TypedResults.NotFound("Group not found");
        }

        var members = await _dbContext.GroupRoles
            .Where(role => role.Group.Id == groupID)
            .Distinct()
            .OrderBy(member => member.Id)
            .SelectMany(role => role.RoleGroupMembers.SelectMany(entity => entity.Members).Concat(role.RoleUserMembers))
            .Skip(100 * page)
            .Take(100)
            .Select(member => new MemberDTO(member.Id, member.Name, Array.Empty<RoleDTO>()))
            .AsSplitQuery()
            .ToListAsync(cancellationToken: HttpContext.RequestAborted);
        return TypedResults.Ok(members.AsEnumerable().DistinctBy(x => x.Id));
    }


    [HttpGet, Route("{groupID:guid}/roles/{roleID:guid}"), Authorize]
    public async Task<Results<Ok<RoleDTO>, NotFound<string>, ForbidHttpResult>> GetGroupRoleByID(Guid groupID, Guid roleID)
    {
        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
                if (!loggedInUserResult.IsSuccessful)
                    return TypedResults.Forbid();

                var user = loggedInUserResult.Value;
                var authorizedGroups = GroupAccessHelper.GetAuthorizedGroupIds(
                    user,
                    _dbContext,
                    requiredGroupPermissions: new[] { PermissionIdentifiers.ManageGroup },
                    ignoreGroupMembership: true
                );

                if (!authorizedGroups.Contains(groupID))
                    return TypedResults.Forbid();

        var roleDTO = await _dbContext.GroupRoles
            .Include(role => role.Group)
            .Include(role => role.Permissions)
            .Include(role => role.RoleUserMembers)
            .Include(role => role.RoleGroupMembers)
            .Where(role => role.GroupId == groupID && role.Id == roleID)
            .Select(role => _groupMapper.RoleToDTO(role))
            .AsSplitQuery()
            .FirstOrDefaultAsync(cancellationToken: HttpContext.RequestAborted);

        if (roleDTO is null)
            return TypedResults.NotFound("Role or Group not found");

        return TypedResults.Ok(roleDTO);
    }

    [HttpGet, Route(""), Authorize]
    public async Task<Results<Ok<IEnumerable<GroupDTO>>, ProblemHttpResult, ForbidHttpResult>> ListAllGroups([FromQuery] int page = 0)
    {
        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
            if (!loggedInUserResult.IsSuccessful)
                return TypedResults.Forbid();

        var user = loggedInUserResult.Value;

        IQueryable<Group> groupsQuery;

        if (user.HasPermission<ApplicationPermission>(PermissionIdentifiers.ManageGroup))
            {
                groupsQuery = _dbContext.Groups;
            }
        else
        {
            var userId = user.Id;

            groupsQuery = _dbContext.Groups.Where(g =>
                g.Roles.Any(r => r.RoleUserMembers.Any(u => u.Id == userId)) ||
                g.Roles.Any(r => r.RoleGroupMembers.Any(gr => gr.Members.Any(m => m.Id == userId)))
                //|| (g.UserEntityOwner != null && g.UserEntityOwner.Id == userId) ||
                //(g.GroupEntityOwner != null && g.GroupEntityOwner.Members.Any(m => m.Id == userId))
            );
        }

        groupsQuery = groupsQuery
                .Include(g => g.Roles).ThenInclude(r => r.RoleUserMembers)
                .Include(g => g.Roles).ThenInclude(r => r.RoleGroupMembers).ThenInclude(gr => gr.Members)
                .Include(g => g.UserEntityOwner)
                .Include(g => g.GroupEntityOwner).ThenInclude(go => go.Members)
                .OrderBy(g => g.Id)
                .Skip(100 * page)
                .Take(100);

        var groups = await groupsQuery
                .Select(g => _groupMapper.GroupToGroupDTO(g))
                .ToListAsync(HttpContext.RequestAborted);

        IEnumerable<GroupDTO> result = groups;
        return TypedResults.Ok(result);
    }

    [HttpGet, Route("statistics"), Authorize]
        public async Task<Results<Ok<IEnumerable<GroupDTO>>, ProblemHttpResult, ForbidHttpResult>> ListAllGroupsForStatistics([FromQuery] int page = 0)
        {
            var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
                if (!loggedInUserResult.IsSuccessful)
                    return TypedResults.Forbid();

            var user = loggedInUserResult.Value;

            IQueryable<Group> groupsQuery;

            if (user.HasPermission<ApplicationPermission>(PermissionIdentifiers.ReadStatistics))
                {
                    groupsQuery = _dbContext.Groups;
                }
            else
            {
                var userId = user.Id;

                groupsQuery = _dbContext.Groups.Where(g =>
                    g.Roles.Any(r => r.RoleUserMembers.Any(u => u.Id == userId)) ||
                    g.Roles.Any(r => r.RoleGroupMembers.Any(gr => gr.Members.Any(m => m.Id == userId)))
                    //|| (g.UserEntityOwner != null && g.UserEntityOwner.Id == userId) ||
                    //(g.GroupEntityOwner != null && g.GroupEntityOwner.Members.Any(m => m.Id == userId))
                );
            }

            groupsQuery = groupsQuery
                    .Include(g => g.Roles).ThenInclude(r => r.RoleUserMembers)
                    .Include(g => g.Roles).ThenInclude(r => r.RoleGroupMembers).ThenInclude(gr => gr.Members)
                    .Include(g => g.UserEntityOwner)
                    .Include(g => g.GroupEntityOwner).ThenInclude(go => go.Members)
                    .OrderBy(g => g.Id)
                    .Skip(100 * page)
                    .Take(100);

            var groups = await groupsQuery
                    .Select(g => _groupMapper.GroupToGroupDTO(g))
                    .ToListAsync(HttpContext.RequestAborted);

            IEnumerable<GroupDTO> result = groups;
            return TypedResults.Ok(result);
        }

    [HttpPost, Route(""), Authorize]
    public async Task<Results<Ok<GroupDTO>, ProblemHttpResult, ForbidHttpResult, NotFound<string>, UnauthorizedHttpResult>> CreateGroup(
        [FromBody] string groupName)
    {
        _logger.LogInformation("Creating group {groupName}", groupName);

        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
                    if (!loggedInUserResult.IsSuccessful)
                        return TypedResults.Forbid();

        var user = loggedInUserResult.Value;
        var hasPermission = user.HasPermission<ApplicationPermission>(PermissionIdentifiers.CreateGroup);
        if (!hasPermission)
            return TypedResults.Forbid();

        var group = await _dbContext.Groups.AddAsync(new Group { Name = groupName, Owner = user},
            HttpContext.RequestAborted);
        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);
        return TypedResults.Ok(_groupMapper.GroupToGroupDTO(group.Entity));
    }
}
