using API.Authorization;
using API.Controllers.RequestTypes;
using API.Data;
using API.Data.Mappers;
using API.Data.Mappers.GroupMapperDTOs;
using Asp.Versioning;
using HVO.Domain.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Quartz.Util;
using EntityMapper = API.Data.Mappers.EntityMapper;

namespace API.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/system"), Authorize]
public class SystemController : ControllerBase
{
    private readonly ILogger<SystemController> _logger;
    private readonly ApplicationDbContext _dbContext;
    private readonly EntityMapper _entityMapper = new();
    private readonly GroupMapper _groupMapper = new();

    public SystemController(ILogger<SystemController> logger,
        ApplicationDbContext dbContext)
    {
        _logger = logger;
        _dbContext = dbContext;
    }

    [HttpGet, Route("entities/users"), Authorize]
    public async Task<Results<Ok<List<UserEntityDTO>>, ProblemHttpResult, ForbidHttpResult>> GetAllUserEntities([FromQuery] int page = 0,
        [FromQuery] string nameStartsWith = "",
        [FromQuery] Guid? groupId = null)
    {
        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = loggedInUserResult.Value;

        IQueryable<UserEntity> query;

        if (groupId.HasValue){
                 var authorizedGroups = GroupAccessHelper.GetAuthorizedGroupIds(
                             user,
                             _dbContext,
                             requiredGroupPermissions: new[] { PermissionIdentifiers.ManageGroup },
                             ignoreGroupMembership: true
                         );

                 if (!authorizedGroups.Any())
                    return TypedResults.Forbid();

                var gId = groupId.Value;

                 query = _dbContext.UserEntities
                             .Include(user => user.MemberOfGroupEntities)
                             .Include(user => user.GroupRoles).ThenInclude(role => role.Group)
                             .Include(user => user.AppRoles)
                             .Where(user =>
                                 user.MemberOfGroupEntities.Any(g => g.Id == gId) ||
                                 user.GroupRoles.Any(gr => gr.Group.Id == gId)
                             )
                             .OrderBy(user => user.Name);
        } else {
            var authorizedGroups = GroupAccessHelper.GetAuthorizedGroupIds(
                    user,
                    _dbContext,
                    requiredGroupPermissions: new[] { PermissionIdentifiers.ManageGroup },
                    ignoreGroupMembership: true
                );

                if (!authorizedGroups.Any())
                    return TypedResults.Forbid();

                query = _dbContext.UserEntities
                    .Include(user => user.MemberOfGroupEntities)
                    .Include(groupEntity => groupEntity.GroupRoles).ThenInclude(x => x.Group)
                    .Include(user => user.GroupRoles)
                    .Include(user => user.AppRoles)
                    .OrderBy(member => member.Name);
        }

        if (!nameStartsWith.IsNullOrWhiteSpace())
        {
            query = query.Where(x => x.Name.StartsWith(nameStartsWith));
        }

        var entities = await query
            .Select(entity => _entityMapper.UserEntityToDTO(entity))
            .ToListAsync(cancellationToken: HttpContext.RequestAborted);

        return TypedResults.Ok(entities);
    }

    [HttpGet, Route("roles"), Authorize, PermissionRequirement(PermissionIdentifiers.CreateRole)]
    public async Task<Results<Ok<List<RoleDTO>>, ProblemHttpResult>> GetAllRoles([FromQuery] int page = 0)
    {
        var applicationRoles = await _dbContext.ApplicationRoles
            .Include(role => role.RoleUserMembers)
            .Include(role => role.RoleGroupMembers)
            .Include(role => role.Permissions)
            .OrderBy(role => role.Id)
            .Select(role => _groupMapper.RoleToDTO(role))
            .ToListAsync(cancellationToken: HttpContext.RequestAborted);

        return TypedResults.Ok(applicationRoles);
    }

    [HttpGet, Route("roles/{roleId:guid}"), Authorize, PermissionRequirement(PermissionIdentifiers.CreateRole)]
    public async Task<Results<Ok<RoleDTO>, NotFound<string>>> GetRoleById(Guid roleId)
    {
        var applicationRole = await _dbContext.ApplicationRoles
            .Include(role => role.RoleUserMembers)
            .Include(role => role.RoleGroupMembers)
            .Include(role => role.Permissions)
            .Where(role => role.Id == roleId)
            .Select(role => _groupMapper.RoleToDTO(role))
            .FirstOrDefaultAsync(cancellationToken: HttpContext.RequestAborted);

        if (applicationRole is null)
            return TypedResults.NotFound("Role could not be found");

        return TypedResults.Ok(applicationRole);
    }

    [HttpPost, Route("roles"), Authorize, PermissionRequirement(PermissionIdentifiers.CreateRole)]
    public async Task<Results<Ok<RoleDTO>, NotFound<string>, ProblemHttpResult>> CreateRole(
        [FromBody] CreateRoleModel roleModel)
    {
        var trackedEntity = _dbContext.ApplicationRoles.Add(new ApplicationRole
        {
            Name = roleModel.Name,
            Permissions = roleModel.PermissionsIdentifiers.Select(x => new ApplicationPermission(x))
                .ToList(),
            RoleGroupMembers = new List<GroupEntity>(),
            RoleUserMembers = new List<UserEntity>(),
        });

        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);
        return TypedResults.Ok(_groupMapper.RoleToDTO(trackedEntity.Entity));
    }

    [HttpDelete, Route("roles/{roleId:guid}"), Authorize, PermissionRequirement(PermissionIdentifiers.DeleteRole)]
    public async Task<Results<Ok<RoleDTO>, NotFound<string>, ProblemHttpResult>> DeleteRole([FromRoute] Guid roleId)
    {

        var trackedEntity = await _dbContext.ApplicationRoles.FirstOrDefaultAsync(x => x.Id == roleId, cancellationToken: HttpContext.RequestAborted);
        if (trackedEntity is null)
        {
            return TypedResults.NotFound("Role does not exist");
        }

        if (string.Equals(trackedEntity.Name, "Default_ApplicationRole", StringComparison.Ordinal))
        {
            return TypedResults.Problem("The default Application role can not and shall not be deleted.", statusCode:500);
        }

        _dbContext.ApplicationRoles.Remove(trackedEntity);
        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);
        return TypedResults.Ok(_groupMapper.RoleToDTO(trackedEntity));
    }

    [HttpDelete, Route("roles/{roleId:guid}/members"), Authorize, PermissionRequirement(PermissionIdentifiers.CreateRole)]
    public async Task<Results<Ok<RoleDTO>, NotFound<string>, ProblemHttpResult>> RemoveUsers(
        Guid roleId, [FromBody] ICollection<Guid> userIds)
    {
        var trackedEntity = await _dbContext.ApplicationRoles
            .Include(role => role.RoleUserMembers)
            .Include(role => role.RoleGroupMembers)
            .FirstOrDefaultAsync(x => x.Id == roleId, cancellationToken: HttpContext.RequestAborted);
        if (trackedEntity is null)
        {
            return TypedResults.NotFound("Role does not exist");
        }

        userIds = userIds.Where(x => x != Guid.Empty)
            .ToList();

        foreach (var entityId in userIds)
        {
            var entity = await _dbContext.UserEntities.Cast<IEntity>().FirstOrDefaultAsync(x => x.Id == entityId,
                cancellationToken: HttpContext.RequestAborted) ?? await _dbContext.GroupEntities.Cast<IEntity>()
                .FirstOrDefaultAsync(x => x.Id == entityId,
                    cancellationToken: HttpContext.RequestAborted);
            if (entity != null)
            {
                switch (entity)
                {
                    case UserEntity userEntity:
                    {
                        trackedEntity.RoleUserMembers.Remove(userEntity);
                        break;
                    }
                    case GroupEntity groupEntity:
                    {
                        trackedEntity.RoleGroupMembers.Remove(groupEntity);
                        break;
                    }
                }
            }
        }

        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);
        return TypedResults.Ok(_groupMapper.RoleToDTO(trackedEntity));
    }

    [HttpPost, Route("roles/{roleId:guid}/members"), Authorize, PermissionRequirement(PermissionIdentifiers.CreateRole)]
    public async Task<Results<Ok<RoleDTO>, NotFound<string>, ProblemHttpResult>> AddUsers(
        Guid roleId, [FromBody] ICollection<Guid> userIds)
    {
        var trackedEntity = await _dbContext.ApplicationRoles
            .Include(role => role.RoleUserMembers)
            .Include(role => role.RoleGroupMembers)
            .FirstOrDefaultAsync(x => x.Id == roleId, cancellationToken: HttpContext.RequestAborted);
        if (trackedEntity is null)
        {
            return TypedResults.NotFound("Role does not exist");
        }

        userIds = userIds.Where(x => x != Guid.Empty)
            .ToList();

        foreach (var entityId in userIds)
        {
            var entity = await _dbContext.UserEntities.Cast<IEntity>().FirstOrDefaultAsync(x => x.Id == entityId,
                cancellationToken: HttpContext.RequestAborted) ?? await _dbContext.GroupEntities.Cast<IEntity>()
                .FirstOrDefaultAsync(x => x.Id == entityId,
                    cancellationToken: HttpContext.RequestAborted);
            if (entity != null)
            {
                switch (entity)
                {
                    case UserEntity userEntity:
                    {
                        trackedEntity.RoleUserMembers.Add(userEntity);
                        break;
                    }
                    case GroupEntity groupEntity:
                    {
                        trackedEntity.RoleGroupMembers.Add(groupEntity);
                        break;
                    }
                }
            }
        }

        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);
        return TypedResults.Ok(_groupMapper.RoleToDTO(trackedEntity));
    }

    [HttpPut, Route("roles"), Authorize, PermissionRequirement(PermissionIdentifiers.CreateRole)]
    public async Task<Results<Ok<List<RoleDTO>>, NotFound<string>, ProblemHttpResult>> UpdateRoles(
        [FromBody] ICollection<UpdateRoleModel> roleModels)
    {
        var applicationRoles = await _dbContext.ApplicationRoles
            .Include(role => role.RoleGroupMembers)
            .Include(role => role.RoleUserMembers)
            .Include(role => role.Permissions)
            .Where(role => roleModels.Select(x => x.Id)
                .Contains(role.Id))
            .OrderBy(role => role.Id)
            .ToListAsync(cancellationToken: HttpContext.RequestAborted);

        if (applicationRoles is null || applicationRoles.Count == 0)
            return TypedResults.NotFound("Role could not be found");

        foreach (var roleModel in roleModels)
        {
            foreach (var applicationRole in applicationRoles)
            {
                applicationRole.UpdateRoleByDTO(roleModel);

                _dbContext.Update(applicationRole);
            }
        }

        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);
        return TypedResults.Ok(applicationRoles.ConvertAll(role => _groupMapper.RoleToDTO(role)));
    }

    [HttpPut, Route("roles/{roleId:guid}"), Authorize, PermissionRequirement(PermissionIdentifiers.CreateRole)]
    public async Task<Results<Ok<RoleDTO>, NotFound<string>, ProblemHttpResult>> UpdateRoleById([FromRoute] Guid roleId,
        [FromBody] CreateRoleModel roleModel)
    {
        var applicationRole = await _dbContext.ApplicationRoles
            .Include(role => role.RoleGroupMembers)
            .Include(role => role.RoleUserMembers)
            .Include(role => role.Permissions)
            .Where(role => role.Id == roleId)
            .FirstOrDefaultAsync(cancellationToken: HttpContext.RequestAborted);

        if (applicationRole is null)
            return TypedResults.NotFound("Role could not be found");

        applicationRole.UpdateRoleByDTO(new UpdateRoleModel(roleId, roleModel.Name, roleModel.PermissionsIdentifiers));

        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);
        return TypedResults.Ok(_groupMapper.RoleToDTO(applicationRole));
    }
}
