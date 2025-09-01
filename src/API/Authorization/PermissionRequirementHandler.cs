using API.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace API.Authorization;

public class PermissionRequirementHandler : AuthorizationHandler<PermissionRequirement>
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PermissionRequirementHandler> _logger;

    public PermissionRequirementHandler(ILogger<PermissionRequirementHandler> logger, IServiceScopeFactory scopeFactory)
    {
        _logger = logger;
        _scopeFactory = scopeFactory;
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var dbContext = _scopeFactory.CreateScope().ServiceProvider.GetRequiredService<ApplicationDbContext>();
        HttpContext httpContext = null;

        switch (context.Resource)
        {
            case HttpContext httpContextFromResource:
                httpContext = httpContextFromResource;
                break;
            case Microsoft.AspNetCore.Mvc.Filters.AuthorizationFilterContext mvcContext:
                httpContext = mvcContext.HttpContext;
                break;
        }

        if (httpContext == null)
        {
            return;
        }

        var groupId = Guid.Empty;
        var routeData = httpContext.GetRouteData();
        var requiresGroup = false;
        if (!string.IsNullOrEmpty(requirement.GroupRouteParameter))
        {
            if (!Guid.TryParse(routeData.Values[requirement.GroupRouteParameter]?.ToString(), out groupId))
            {
                return;
            }
            requiresGroup = true;
        }
        var getLoggedInUserResult = await httpContext.GetLoggedInUserAsync(dbContext);

        if (!getLoggedInUserResult.IsSuccessful)
        {
            return;
        }
        var loggedInUser = getLoggedInUserResult.Value;

        bool hasPermission;
        if(requiresGroup){
            var group = await dbContext.Groups.FirstOrDefaultAsync(x => x.Id == groupId, cancellationToken: httpContext.RequestAborted);

            // Check if user is the owner of the group
            if (group != null && (group.UserOwnerId == loggedInUser.Id || loggedInUser.MemberOfGroupEntities.Any(x => x.Id == group.GroupOwnerId)))
            {
                context.Succeed(requirement);
                return;
            }
            hasPermission = loggedInUser.HasPermission<IPermission>(requirement.Permission, groupId);

        }
        else
        {
            var appRoles = await dbContext.ApplicationRoles.Include(x => x.Permissions)
                .Include(x => x.RoleUserMembers)
                .Include(x => x.RoleGroupMembers)
                .Where(x => x.RoleUserMembers.Any(y => y.Id == loggedInUser.Id) || x.RoleGroupMembers.Any(y => y.Id == loggedInUser.Id))
                .ToListAsync(cancellationToken: httpContext.RequestAborted);
            hasPermission = appRoles.HasPermission(requirement.Permission);
        }

        // Check if user has permission within the group
        if(hasPermission){
            context.Succeed(requirement);
        }
    }
}
