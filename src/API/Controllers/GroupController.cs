using API.Authorization;
using API.Controllers.CsvExport.Resolver;
using API.Controllers.RequestTypes;
using API.Data;
using API.Data.Mappers.GroupMapperDTOs;
using API.Filters;
using Asp.Versioning;
using HVO.Domain;
using HVO.Domain.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace API.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/group")]
[EncryptedRequest(Required = true)]
[E2eeBinaryRequest]
public class GroupController : ControllerBase
{
    private readonly ILogger<ProtocolController> _logger;
    private readonly ApplicationDbContext _dbContext;
    private readonly IConfiguration _configuration;
    private readonly Data.Mappers.GroupMapper _groupMapper = new();

    public GroupController(ILogger<ProtocolController> logger, ApplicationDbContext dbContext, IConfiguration configuration)
    {
        _logger = logger;
        _dbContext = dbContext;
        _configuration = configuration;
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

        if (foundGroup is null || foundGroup.IsArchived)
        {
            return TypedResults.NotFound("Group not found or archived");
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
            ignoreGroupMembership: true,
            observeParentsAndAdd: true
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

        if (foundGroup is null || foundGroup.IsArchived)
        {
            return TypedResults.NotFound("Group not found or archived");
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
            ignoreGroupMembership: true,
            observeParentsAndAdd: true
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
            ignoreGroupMembership: true,
            observeParentsAndAdd: true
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
            ignoreGroupMembership: true,
            observeParentsAndAdd: true
        );

        if (!authorizedGroups.Contains(groupID))
            return TypedResults.Forbid();

        _logger.LogInformation("Creating roles '{role}' for  group {groupID}",
            string.Join(", ", roleModels.Select(x => x.Name)), groupID);

        foreach (var roleDTO in roleModels.ToList()
                     .Where(roleDTO => roleDTO.Name.Length == 0))
        {
            _logger.LogInformation("Role is invalid");
            roleModels.Remove(roleDTO);
        }

        _logger.LogTrace("Creating Query for adding roles to group {groupID}", groupID);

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

                _logger.LogInformation("Updating role {roleId} for group {groupID}", roleModel.Id, groupID);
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
            ignoreGroupMembership: true,
            observeParentsAndAdd: true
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

        if (foundGroup is null || foundGroup.IsArchived)
        {
            return TypedResults.NotFound("Group not found or archived");
        }

        var allMembers = await _dbContext.GroupRoles
            .Where(role => role.Group.Id == groupID)
            .Distinct()
            .OrderBy(member => member.Id)
            .SelectMany(role => role.RoleGroupMembers.SelectMany(entity => entity.Members).Concat(role.RoleUserMembers))
            .AsSplitQuery()
            .ToListAsync(cancellationToken: HttpContext.RequestAborted);

        // Only with HiOrg: hides users who are not visible.
        IEnumerable<UserEntity> filteredMembers = allMembers;
        var authProvider = _configuration["AuthProviderId"]?.Trim().ToLowerInvariant();
        if (string.Equals(authProvider, "hiorg", StringComparison.Ordinal) && user.HiorgGroupNames != null && user.HiorgGroupNames.Count > 0)
        {
            var visibleUserIds = await HiorgVisibilityFilterHelper.GetVisibleUserIdsAsync(
                user,
                _dbContext,
                allMembers
            );

            filteredMembers = allMembers.Where(member => visibleUserIds.Contains(member.Id));
        }

        var members = filteredMembers
            .DistinctBy(x => x.Id)
            .OrderBy(member => member.Id)
            .Skip(500 * page)
            .Take(500)
            .Select(member => new MemberDTO(member.Id, member.Name, Array.Empty<RoleDTO>()))
            .ToList();

        return TypedResults.Ok(members.AsEnumerable());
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

        var foundGroup = await _dbContext.Groups
            .FirstOrDefaultAsync(group => group.Id == groupID,
                cancellationToken: HttpContext.RequestAborted);

        if (foundGroup is null || foundGroup.IsArchived)
        {
            return TypedResults.NotFound("Group not found or archived");
        }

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
    public async Task<Results<Ok<IEnumerable<GroupDTO>>, ProblemHttpResult, ForbidHttpResult>> ListAllGroups()
    {
        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = loggedInUserResult.Value;

        var canSeeArchived = user.HasPermission<ApplicationPermission>(PermissionIdentifiers.ManageGroup);

        HashSet<Guid> authorizedIds;
        if (canSeeArchived)
        {
            var allIds = await _dbContext.Groups
                .Select(g => g.Id)
                .ToListAsync(HttpContext.RequestAborted);
            authorizedIds = allIds.ToHashSet();
        }
        else
        {
            authorizedIds = GroupAccessHelper.GetAuthorizedGroupIds(
                user,
                dbContext: _dbContext,
                requiredGroupPermissions: new[] { PermissionIdentifiers.ManageGroup }
            ).ToHashSet();
        }

        var result = await _dbContext.Groups.AsNoTracking()
            .Where(g => authorizedIds.Contains(g.Id))
            .Where(g => canSeeArchived || !g.IsArchived)
            .OrderBy(g => g.Id)
            .Select(g => _groupMapper.GroupToGroupDTO(g))
            .ToListAsync(HttpContext.RequestAborted);

    return TypedResults.Ok(result.AsEnumerable());
    }

    [HttpPost, Route("allowed/template"), Authorize]
    public async Task<Results<Ok<Dictionary<string, List<GroupDTO>>>, ProblemHttpResult, ForbidHttpResult>>
    loadGroupsFromAllowedList([FromBody] API.Controllers.RequestTypes.LoadGroupsFromAllowedListDTO body, CancellationToken ct)
    {
        var templateIds = body?.TemplateIds;
        _logger.LogInformation("Entered loadGroupsFromAllowedList. Bound templateIds_count={Count}, preview={Preview}", templateIds == null ? 0 : templateIds.Count, templateIds != null ? string.Join(',', templateIds.Take(5)) : "<null>");
        _logger.LogDebug("ModelState valid={IsValid}; Errors={Errors}", ModelState.IsValid, string.Join(';', ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage)));

        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = loggedInUserResult.Value;
        var userId = user.Id;

        var templateSet = new HashSet<string>(
        (templateIds ?? Enumerable.Empty<string>())
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim()),
        StringComparer.Ordinal);

        if (templateSet.Count == 0)
            return TypedResults.Ok(new Dictionary<string, List<GroupDTO>>(StringComparer.Ordinal));

        var groupMembershipIds = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            _dbContext,
            requiredGroupPermissions: new[] { PermissionIdentifiers.WriteProtocols, PermissionIdentifiers.ReadTemplates }
        );

        if (groupMembershipIds.Count == 0)
            return TypedResults.Ok(new Dictionary<string, List<GroupDTO>>(StringComparer.Ordinal));

        var groupMembershipSet = groupMembershipIds.ToHashSet();

        var rows = await (
            from l  in _dbContext.GroupParentChildLinks.AsNoTracking()
            join g  in _dbContext.Groups.AsNoTracking() on l.ChildId  equals g.Id
            join pg in _dbContext.Groups.AsNoTracking() on l.ParentId equals pg.Id
            where
                groupMembershipSet.Contains(g.Id)
                && !g.IsArchived
                && !pg.IsArchived
                && l.AllowedTemplateIdsToView != null
                && l.AllowedTemplateIdsToView.Any(tid => templateSet.Contains(tid))
            select new
            {
                Group = g,
                View  = l.AllowedTemplateIdsToView!
            }
        ).ToListAsync(ct);

        var result = new Dictionary<string, List<GroupDTO>>(StringComparer.Ordinal);
        foreach (var r in rows)
        {
            var dto = _groupMapper.GroupToGroupDTO(r.Group);
            foreach (var tid in r.View.Where(templateSet.Contains).Distinct(StringComparer.Ordinal))
            {
                if (!result.TryGetValue(tid, out var list))
                {
                    list = new List<GroupDTO>();
                    result[tid] = list;
                }
                if (!list.Any(x => x.Id == dto.Id))
                    list.Add(dto);
            }
        }

        return TypedResults.Ok(result);
    }

    [HttpGet, Route("statistics"), Authorize]
    public async Task<Results<Ok<IEnumerable<GroupDTO>>, ProblemHttpResult, ForbidHttpResult>> ListAllGroupsForStatistics()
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
            // The groups that the statistics and the export allow.
            var authorizedGroupIds = GroupAccessHelper.GetStatisticGroupIds(user, _dbContext, includeChildGroups: true);

            groupsQuery = _dbContext.Groups.Where(g => authorizedGroupIds.Contains(g.Id));
        }

        groupsQuery = groupsQuery
                .Where(g => !g.IsArchived)
                .Include(g => g.Roles).ThenInclude(r => r.RoleUserMembers)
                .Include(g => g.Roles).ThenInclude(r => r.RoleGroupMembers).ThenInclude(gr => gr.Members)
                .Include(g => g.UserEntityOwner)
                .Include(g => g.GroupEntityOwner).ThenInclude(go => go.Members)
                .OrderBy(g => g.Id);

        var groups = await groupsQuery
                .Select(g => _groupMapper.GroupToGroupDTO(g))
                .ToListAsync(HttpContext.RequestAborted);

        IEnumerable<GroupDTO> result = groups;
        return TypedResults.Ok(result);
    }

    // Groups for the filter of the protocol list. Only contains groups whose protocols the user may see.
    [HttpGet, Route("protocols"), Authorize]
    public async Task<Results<Ok<IEnumerable<GroupDTO>>, ProblemHttpResult, ForbidHttpResult>> ListGroupsForProtocolFilter()
    {
        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = loggedInUserResult.Value;

        var (memberGroups, readProtocols, readGroupProtocols, readChildGroupProtocols) =
            GroupAccessHelper.GetProtocolAccessGroups(user, _dbContext);

        var authorizedIds = new HashSet<Guid>(memberGroups);
        authorizedIds.UnionWith(readProtocols);
        authorizedIds.UnionWith(readGroupProtocols);
        authorizedIds.UnionWith(readChildGroupProtocols);

        if (!authorizedIds.Any())
            return TypedResults.Ok(Enumerable.Empty<GroupDTO>());

        var result = await _dbContext.Groups.AsNoTracking()
            .Where(g => authorizedIds.Contains(g.Id) && !g.IsArchived)
            .OrderBy(g => g.Name)
            .Select(g => _groupMapper.GroupToGroupDTO(g))
            .ToListAsync(HttpContext.RequestAborted);

        return TypedResults.Ok(result.AsEnumerable());
    }

    [HttpGet, Route("names"), Authorize]
    public async Task<Results<Ok<Dictionary<string, string>>, ForbidHttpResult>> ListGroupNamesForProtocols(CancellationToken ct)
    {
        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = loggedInUserResult.Value;

        var (memberGroups, readProtocols, readGroupProtocols, readChildGroupProtocols) =
            GroupAccessHelper.GetProtocolAccessGroups(user, _dbContext);

        var visibleIds = new HashSet<Guid>(memberGroups);
        visibleIds.UnionWith(readProtocols);
        visibleIds.UnionWith(readGroupProtocols);
        visibleIds.UnionWith(readChildGroupProtocols);

        var evalAuth = await new EvaluationAuthorizationService(_dbContext).BuildForUserAsync(user);
        visibleIds.UnionWith(evalAuth.DirectManageGroups);

        if (evalAuth.ParentsWithChildAccess.Any())
        {
            var parentLinks = await _dbContext.GroupParentChildLinks
                .AsNoTracking()
                .Where(l => evalAuth.ParentsWithChildAccess.Contains(l.ParentId))
                .Select(l => l.AllowedTemplateIdsToView)
                .ToListAsync(ct);

            var templateIds = parentLinks
                .SelectMany(view => view ?? Enumerable.Empty<string>())
                .Select(t => t?.Trim())
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Distinct(StringComparer.Ordinal);

            foreach (var templateId in templateIds)
            {
                visibleIds.UnionWith(await GroupAccessHelper.GetReachableChildrenByViewTemplateAsync(
                    _dbContext, evalAuth.ParentsWithChildAccess, templateId!, includeArchivedGroups: false, ct: ct));
            }
        }

        if (visibleIds.Count == 0)
            return TypedResults.Ok(new Dictionary<string, string>(StringComparer.Ordinal));

        var names = await _dbContext.Groups
            .AsNoTracking()
            .Where(g => visibleIds.Contains(g.Id))
            .ToDictionaryAsync(g => g.Id, g => g.Name, ct);

        var displayNames = await GroupDisplayNames.DisambiguateAsync(_dbContext, names, ct);

        return TypedResults.Ok(displayNames.ToDictionary(
            entry => entry.Key.ToString(),
            entry => entry.Value,
            StringComparer.Ordinal));
    }

    [HttpPost, Route(""), Authorize]
    public async Task<Results<Ok<GroupDTO>, ProblemHttpResult, ForbidHttpResult, NotFound<string>, UnauthorizedHttpResult, Conflict<string>>> CreateGroup(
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

        var trimmedName = groupName?.Trim();
        if (string.IsNullOrWhiteSpace(trimmedName))
            return TypedResults.Conflict("Group name is required");

        var exists = await _dbContext.Groups.AnyAsync(g => g.Name.ToLower() == trimmedName.ToLower(), HttpContext.RequestAborted);
        if (exists)
            return TypedResults.Conflict("Group with same name exists");

        var group = await _dbContext.Groups.AddAsync(new Group { Name = trimmedName, Owner = user },
            HttpContext.RequestAborted);
        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);
        return TypedResults.Ok(_groupMapper.GroupToGroupDTO(group.Entity));
    }

    [HttpPost, Route("{groupID:guid}/archive"), Authorize]
    public async Task<Results<Ok<GroupDTO>, NotFound<string>, ForbidHttpResult, BadRequest, Conflict<string>>> ArchiveGroup([FromRoute] Guid groupID)
    {
        if (groupID == Guid.Empty)
            return TypedResults.BadRequest();

        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = loggedInUserResult.Value;

        var authorizedGroups = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            _dbContext,
            requiredGroupPermissions: new[] { PermissionIdentifiers.DeleteGroup, PermissionIdentifiers.ManageGroup },
            ignoreGroupMembership: true,
            observeParentsAndAdd: true
        );

        if (!authorizedGroups.Contains(groupID))
            return TypedResults.Forbid();

        var foundGroup = await _dbContext.Groups
            .FirstOrDefaultAsync(g => g.Id == groupID, cancellationToken: HttpContext.RequestAborted);

        if (foundGroup is null)
            return TypedResults.NotFound("Group not found");

        if (foundGroup.IsArchived)
            return TypedResults.BadRequest();

        // A group with subgroups cannot be archived.
        var hasChildren = await _dbContext.GroupParentChildLinks
            .AsNoTracking()
            .AnyAsync(l => l.ParentId == groupID, HttpContext.RequestAborted);

        if (hasChildren)
            return TypedResults.Conflict("Group has child groups and cannot be archived");

        foundGroup.IsArchived = true;
        _dbContext.Update(foundGroup);
        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);

        return TypedResults.Ok(_groupMapper.GroupToGroupDTO(foundGroup));
    }

    [HttpGet, Route("hierarchy"), Authorize] // TODO: simplify
    public async Task<Results<Ok<IEnumerable<GroupHierarchyDTO>>, ProblemHttpResult, ForbidHttpResult>> ListAllGroupsForHirarchy()
    {
        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = loggedInUserResult.Value;
        bool canSeeArchived = user.HasPermission<ApplicationPermission>(PermissionIdentifiers.ManageGroup);

        var groupsList = await _dbContext.Groups.AsNoTracking()
            .Where(g => canSeeArchived || !g.IsArchived)
            .Select(g => new { g.Id, g.Name, g.IsArchived })
            .ToListAsync(HttpContext.RequestAborted);

        var visibleGroupIds = groupsList.Select(x => x.Id).ToHashSet();

        var links = await _dbContext.GroupParentChildLinks.AsNoTracking()
            .Where(l => visibleGroupIds.Contains(l.ParentId) && visibleGroupIds.Contains(l.ChildId))
            .Select(l => new
            {
                l.ParentId,
                l.ChildId,
                Eval = l.AllowedTemplateIdsToEvaluate ?? new List<string>(),
                View = l.AllowedTemplateIdsToView ?? new List<string>()
            })
            .ToListAsync(HttpContext.RequestAborted);

        var childrenByParent = links
            .GroupBy(l => l.ParentId)
            .ToDictionary(
                g => g.Key,
                g => g.Select(x => new ChildLinkDTO(
                        x.ChildId,
                        x.Eval.Distinct().ToArray(),
                        x.View.Distinct().ToArray()))
                    .ToArray()
            );

        bool hasGlobalEditHierarchy = user.HasPermission<ApplicationPermission>(PermissionIdentifiers.EditHierarchy);
        HashSet<Guid> authorizedIds;
        if (hasGlobalEditHierarchy)
        {
            authorizedIds = visibleGroupIds;
        }
        else
        {
            var seedGroupIds = GroupAccessHelper.GetAuthorizedGroupIds(
                user,
                _dbContext,
                requiredGroupPermissions: new[] { PermissionIdentifiers.EditHierarchy },
                ignoreGroupMembership: false
            ).Where(visibleGroupIds.Contains).ToList();

            if (seedGroupIds.Count == 0)
                return TypedResults.Ok(Enumerable.Empty<GroupHierarchyDTO>());

            authorizedIds = new HashSet<Guid>(seedGroupIds);
            var queue = new Queue<Guid>(seedGroupIds);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                if (!childrenByParent.TryGetValue(current, out var kids))
                    continue;
                foreach (var k in kids)
                    if (authorizedIds.Add(k.ChildId))
                        queue.Enqueue(k.ChildId);
            }
        }
        var result = groupsList
            .Where(g => authorizedIds.Contains(g.Id))
            .Select(g =>
            {
                var rawKids = childrenByParent.TryGetValue(g.Id, out var kids) ? kids : Array.Empty<ChildLinkDTO>();
                var filteredKids = rawKids.Where(k => authorizedIds.Contains(k.ChildId)).ToArray();
                return new GroupHierarchyDTO(g.Id, g.Name, g.IsArchived, filteredKids);
            })
            .ToList();

        return TypedResults.Ok<IEnumerable<GroupHierarchyDTO>>(result);
    }

    [HttpGet, Route("hierarchy/require/writeTemplate"), Authorize]
    public async Task<Results<Ok<IEnumerable<GroupHierarchyDTO>>, ProblemHttpResult, ForbidHttpResult>>
    ListAllGroupsForHirarchyWithWriteTemplate()
    {
        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = loggedInUserResult.Value;

        var authorizedIds = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: _dbContext,
            requiredGroupPermissions: new[] { PermissionIdentifiers.WriteTemplates },
            observeParentsAndAdd: true,
            includeArchivedGroups: true
        ).ToHashSet();

        var groups = await _dbContext.Groups
            .AsNoTracking()
            .Where(g => authorizedIds.Contains(g.Id))
            .Where(g => !g.IsArchived)
            .Select(g => new { g.Id, g.Name, g.IsArchived })
            .ToListAsync(HttpContext.RequestAborted);

        var visibleIds = groups.Select(g => g.Id).ToHashSet();

        var links = await _dbContext.GroupParentChildLinks
            .Where(l => visibleIds.Contains(l.ParentId) && visibleIds.Contains(l.ChildId))
            .Select(l => new { l.ParentId, l.ChildId })
            .ToListAsync(HttpContext.RequestAborted);

        var childrenByParent = links
            .GroupBy(l => l.ParentId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.ChildId).Distinct().ToArray());

        var result = groups
            .Select(g =>
            {
                var kids = childrenByParent.TryGetValue(g.Id, out var arr) ? arr : Array.Empty<Guid>();
                var childDtos = kids.Select(id => new ChildLinkDTO(id, Array.Empty<string>(), Array.Empty<string>()))
                                    .ToArray();
                return new GroupHierarchyDTO(g.Id, g.Name, g.IsArchived, childDtos);
            })
            .ToList();

        return TypedResults.Ok<IEnumerable<GroupHierarchyDTO>>(result);
    }

    [HttpPost, Route("{parentId:guid}/children"), Authorize]
    public async Task<Results<
        Ok<GroupDTO>,
        NotFound<string>,
        BadRequest,
        Conflict<string>,
        ForbidHttpResult>>
    createChildAndAddToExistingGroup([FromRoute] Guid parentId, [FromBody] string groupName)
    {
        if (parentId == Guid.Empty || string.IsNullOrWhiteSpace(groupName))
            return TypedResults.BadRequest();

        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();
        var user = loggedInUserResult.Value;

        var authorizedGroups = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            _dbContext,
            requiredGroupPermissions: new[] { PermissionIdentifiers.CreateGroup, PermissionIdentifiers.EditHierarchy },
            observeHierarchyAndAdd: true,
            pathFromGroupId: parentId,
            includeStartGroupInResult: true
        );

        if (!authorizedGroups.Contains(parentId))
            return TypedResults.Forbid();

        var parent = await _dbContext.Groups
            .Include(g => g.Children)
            .FirstOrDefaultAsync(g => g.Id == parentId, HttpContext.RequestAborted);

        if (parent is null)
            return TypedResults.NotFound("Parent group not found");

        var canSeeArchived = user.HasPermission<ApplicationPermission>(PermissionIdentifiers.ManageGroup);
        if (!canSeeArchived && parent.IsArchived)
            return TypedResults.Conflict("Parent group is archived");

        var trimmedName = groupName.Trim();
        var exists = await _dbContext.Groups.AnyAsync(g => g.Name.ToLower() == trimmedName.ToLower(), HttpContext.RequestAborted);
        if (exists)
            return TypedResults.Conflict("Group with same name exists");

        var child = new Group
        {
            Name = trimmedName,
            Owner = user
        };

        await _dbContext.Groups.AddAsync(child, HttpContext.RequestAborted);
        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);

        var link = new GroupParentChildLink
        {
            ParentId = parent.Id,
            ChildId = child.Id,
            AllowedTemplateIdsToEvaluate = new List<string>(),
            AllowedTemplateIdsToView = new List<string>()
        };

        // Older data can have no collection here.
        parent.Children ??= new HashSet<GroupParentChildLink>();
        parent.Parents ??= new HashSet<GroupParentChildLink>();
        child.Parents ??= new HashSet<GroupParentChildLink>();
        child.Children ??= new HashSet<GroupParentChildLink>();

        parent.Children.Add(link);
        child.Parents.Add(link);

        _dbContext.GroupParentChildLinks.Add(link);
        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);

        return TypedResults.Ok(_groupMapper.GroupToGroupDTO(child));
    }

    [HttpPost, Route("{parentId:guid}/children/{childId:guid}"), Authorize]
    public async Task<Results<
        Ok<GroupDTO>,
        NotFound<string>,
        BadRequest,
        Conflict<string>,
        ForbidHttpResult>>
    AddExistingChildToParent([FromRoute] Guid parentId, [FromRoute] Guid childId)
    {
        if (parentId == Guid.Empty || childId == Guid.Empty || parentId == childId)
            return TypedResults.BadRequest();

        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();
        var user = loggedInUserResult.Value;

        // Needs EditHierarchy for the new parent, the group itself and its current parents.
        var hasGlobalEditHierarchy = user.HasPermission<ApplicationPermission>(PermissionIdentifiers.EditHierarchy);

        HashSet<Guid>? authorizedForEdit = null;
        if (!hasGlobalEditHierarchy)
        {
            authorizedForEdit = GroupAccessHelper.GetAuthorizedGroupIds(
                user,
                _dbContext,
                requiredGroupPermissions: new[] { PermissionIdentifiers.EditHierarchy },
                ignoreGroupMembership: false,
                observeParentsAndAdd: true
            ).ToHashSet();

            if (!authorizedForEdit.Contains(parentId))
                return TypedResults.Forbid();
        }

        var parent = await _dbContext.Groups
            .Include(g => g.Children)
            .FirstOrDefaultAsync(g => g.Id == parentId, HttpContext.RequestAborted);

        if (parent is null)
            return TypedResults.NotFound("Parent group not found");

        var canSeeArchived = user.HasPermission<ApplicationPermission>(PermissionIdentifiers.ManageGroup);
        if (!canSeeArchived && parent.IsArchived)
            return TypedResults.Conflict("Parent group is archived");

        var child = await _dbContext.Groups
            .Include(g => g.Parents)
            .Include(g => g.Children)
            .FirstOrDefaultAsync(g => g.Id == childId, HttpContext.RequestAborted);

        if (child is null)
            return TypedResults.NotFound("Child group not found");

        // Older data can have no collection here.
        parent.Children ??= new HashSet<GroupParentChildLink>();
        parent.Parents ??= new HashSet<GroupParentChildLink>();
        child.Parents ??= new HashSet<GroupParentChildLink>();
        child.Children ??= new HashSet<GroupParentChildLink>();

        if (!hasGlobalEditHierarchy && child.Parents.Any())
        {
            var existingParentIds = child.Parents.Select(l => l.ParentId).ToList();
            if (existingParentIds.Any(pid => !authorizedForEdit!.Contains(pid)))
                return TypedResults.Forbid();
        }

        if (!hasGlobalEditHierarchy && !authorizedForEdit!.Contains(childId) && !await IsOwnGroupWithoutMembers(child, user))
            return TypedResults.Forbid();

        // The new subgroup must not have subgroups.
        if (child.Children.Any())
            return TypedResults.Conflict("Child group has children and cannot be attached");

        // Moves the group: removes the links to its old parents.
        var existingLinks = await _dbContext.GroupParentChildLinks
            .Where(l => l.ChildId == childId)
            .ToListAsync(HttpContext.RequestAborted);

        if (existingLinks.Any())
        {
            _dbContext.GroupParentChildLinks.RemoveRange(existingLinks);
        }

        var link = new GroupParentChildLink
        {
            ParentId = parent.Id,
            ChildId = child.Id,
            AllowedTemplateIdsToEvaluate = new List<string>(),
            AllowedTemplateIdsToView = new List<string>()
        };

        parent.Children.Add(link);
        child.Parents.Add(link);

        _dbContext.GroupParentChildLinks.Add(link);
        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);

        return TypedResults.Ok(_groupMapper.GroupToGroupDTO(child));
    }

    // A new group can be attached by its creator as long as nobody has joined it.
    private async Task<bool> IsOwnGroupWithoutMembers(Group group, UserEntity user)
    {
        if (group.UserOwnerId != user.Id)
            return false;

        return !await _dbContext.GroupRoles
            .IgnoreQueryFilters()
            .AnyAsync(role => role.GroupId == group.Id && (role.RoleUserMembers.Any() || role.RoleGroupMembers.Any()), HttpContext.RequestAborted);
    }
}
