using System.Globalization;
using Microsoft.AspNetCore.Authorization;

namespace API.Authorization;

public class PermissionRequirementAttribute : AuthorizeAttribute
{
    private const string PolicyPrefix = "Permission";

    public PermissionRequirementAttribute(string permission, string? groupRouteParameter = null)
    {
        Policy = string.Join("@", PolicyPrefix, permission.ToUpper(CultureInfo.CurrentCulture), groupRouteParameter?.ToUpper(CultureInfo.CurrentCulture) ?? string.Empty);
    }
}
