using API.Controllers;
using API.Controllers.RequestTypes;
using Microsoft.EntityFrameworkCore;

namespace API.Data;

public static class RoleExtensions
{
    public static void UpdateRoleByDTO<TPermission>(this IRole<TPermission> role, UpdateRoleModel roleModel) where TPermission: IPermission, new()
    {
        if (!string.IsNullOrEmpty(roleModel.Name))
        {
            role.Name = roleModel.Name;
        }

        var permissions = roleModel.PermissionsIdentifiers.Select(x => new TPermission{Identifier = x});
        var oldPermissions = role.Permissions.ToList();

        var toBeRemoved = oldPermissions.Where(x => !permissions.Contains(x));
        var toBeAdded = permissions.Where(x => !oldPermissions.Contains(x));

        foreach (var permission in toBeRemoved)
        {
            role.Permissions.Remove(permission);
        }

        foreach (var permission in toBeAdded)
        {
            role.Permissions.Add(permission);
        }
    }
}
