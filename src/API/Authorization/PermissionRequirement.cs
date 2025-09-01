using Microsoft.AspNetCore.Authorization;

namespace API.Authorization;

public class PermissionRequirement : IAuthorizationRequirement
{
    public string Permission { get; }
    public string? GroupRouteParameter { get; }

    public PermissionRequirement(string permission, string? groupRouteParameter = null)
    {
        GroupRouteParameter = groupRouteParameter;
        Permission = permission;
    }
}
