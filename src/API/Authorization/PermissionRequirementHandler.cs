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
        using var scope = _scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        HttpContext? httpContext = null;

        if (context.Resource is HttpContext httpContextFromResource)
        {
            httpContext = httpContextFromResource;
        }
        else if (context.Resource is Microsoft.AspNetCore.Mvc.Filters.AuthorizationFilterContext mvcContext)
        {
            httpContext = mvcContext.HttpContext;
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
            if (routeData.Values.TryGetValue(requirement.GroupRouteParameter, out var routeValue) &&
                Guid.TryParse(routeValue?.ToString(), out groupId))
            {
                requiresGroup = true;
            }
            else
            {
                return;
            }
        }

        var getLoggedInUserResult = await httpContext.GetLoggedInUserAsync(dbContext);

        if (!getLoggedInUserResult.IsSuccessful)
        {
            return;
        }
        var loggedInUser = getLoggedInUserResult.Value;

        bool hasPermission = false;
        if(requiresGroup){
            var group = await dbContext.Groups.FirstOrDefaultAsync(x => x.Id == groupId, cancellationToken: httpContext.RequestAborted);

            if (group != null && (group.UserOwnerId == loggedInUser.Id || loggedInUser.MemberOfGroupEntities.Any(x => x.Id == group.GroupOwnerId)))
            {
                context.Succeed(requirement);
                return;
            }

            hasPermission = loggedInUser.HasPermission<IPermission>(requirement.Permission, groupId);

        }
        else
        {
            var appRoles = await dbContext.ApplicationRoles
                .Include(x => x.Permissions)
                .Include(x => x.RoleUserMembers)
                .Include(x => x.RoleGroupMembers)
                .Where(x => x.RoleUserMembers.Any(y => y.Id == loggedInUser.Id) || x.RoleGroupMembers.Any(y => y.Id == loggedInUser.Id))
                .ToListAsync(cancellationToken: httpContext.RequestAborted);

            hasPermission = appRoles.HasPermission(requirement.Permission);
        }

        if(hasPermission){
            _logger.LogInformation("User has permission {Permission} for group {GroupId}", requirement.Permission, groupId);
            context.Succeed(requirement);
        }
    }
}
