namespace API.Data;

public static class EntityExtensions
{
    public static bool IsInGroup(this IEntity entity, string groupName)
    {
        return entity.GroupRoles.Any(gr => string.Equals(gr.Group.Name, groupName, StringComparison.Ordinal));
    }

    public static bool IsInGroup(this IEntity entity, Group group)
    {
        return entity.GroupRoles.Any(gr => string.Equals(gr.Group.Name, group.Name, StringComparison.Ordinal));
    }

    public static bool IsInGroup(this IEntity entity, GroupRole groupRole)
    {
        return entity.GroupRoles.Any(gr => string.Equals(gr.Group.Name, groupRole.Group.Name, StringComparison.Ordinal));
    }

    public static IEnumerable<T> GetAllPermissions<T>(this IEntity entity, string group = "") where T: IPermission
    {
        // ApplicationRoles
        if (group?.Length == 0)
        {
            return entity.GetAllPermissions<T>(Guid.Empty);
        }

        var groupId = entity.GroupRoles.FirstOrDefault(gr => string.Equals(gr.Group.Name, group, StringComparison.Ordinal))?.Group.Id;
        return entity.GetAllPermissions<T>(groupId);
    }

    public static IEnumerable<T> GetAllPermissions<T>(this IEntity entity, Guid? groupID) where T: IPermission
    {
        var roles = new List<IRole<T>>();
        // ApplicationRoles
        if (groupID == null || groupID == Guid.Empty)
        {
            roles.AddRange(entity.AppRoles.Cast<IRole<T>>() ?? []);
        }
        else
        {
            var groupRoles = entity.GroupRoles.Where(groupRole => groupRole.Group.Id == groupID).Cast<IRole<T>>();
            roles.AddRange(groupRoles ?? []);
        }


        var permissions = roles.SelectMany(role => role.Permissions).Distinct();
        return permissions;
    }

    public static bool HasPermission<T>(this IEntity entity, string permission, string group = "") where T: IPermission
    {
        if (group?.Length == 0)
        {
            return entity.HasPermission<T>(permission, Guid.Empty);
        }
        var groupID = entity.GroupRoles.FirstOrDefault(gr => string.Equals(gr.Group.Name, group, StringComparison.Ordinal))?.Group.Id;
        return entity.HasPermission<T>(permission, groupID);
    }

    private static IEnumerable<IRole<T>> GetRoles<T>(this IEntity entity, Guid? groupID) where T: IPermission
    {
        // ApplicationRoles
        if (groupID == null || groupID == Guid.Empty)
        {
            return entity.AppRoles.Cast<IRole<T>>() ?? [];
        }

        var groupRoles = entity.GroupRoles.Where(groupRole => groupRole.Group.Id == groupID).Cast<IRole<T>>();
        return groupRoles.ToArray();
    }

    public static bool HasPermission<T>(this IEntity entity, string permission, Guid? groupID) where T: IPermission
    {
        var roles = entity.GetRoles<T>(groupID);

        // Get permission from the earliest highest priority role
        return roles.Any(role => role.Permissions.Any(x => string.Equals(x.Identifier, permission, StringComparison.OrdinalIgnoreCase)));
    }

    public static bool HasPermission<T>(this IEnumerable<IRole<T>> roles, string permission) where T: IPermission
    {
        return roles.Any(role => role.Permissions.Any(x => string.Equals(x.Identifier, permission, StringComparison.OrdinalIgnoreCase)));
    }

    public static IEnumerable<T> GetAllPermissions<T>(this IEnumerable<IRole<T>> roles) where T: IPermission
    {
        return roles.SelectMany(role => role.Permissions).Distinct();
    }

    public static bool HasPermission<T>(this IEntity entity, string permission, IEnumerable<string> groups) where T: IPermission
    {
        return groups.Any(group => entity.HasPermission<T>(permission, group));
    }
    public static bool HasPermission<T>(this IEntity entity, string permission, IEnumerable<Guid> groupIDs) where T: IPermission
    {
        return groupIDs.Any(groupID => entity.HasPermission<T>(permission, groupID));
    }
}
