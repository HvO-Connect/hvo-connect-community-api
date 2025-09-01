namespace API.Data;

public static class GroupAccessHelper
{
    public static List<Guid> GetAuthorizedGroupIds(
        UserEntity user,
        ApplicationDbContext? dbContext = null,
        IEnumerable<string>? standardPermissions = null,
        IEnumerable<string>? requiredGroupPermissions = null,
        bool includeSelfMembership = false,
        bool ignoreGroupMembership = false)
    {
        var resultGroupIds = new HashSet<Guid>();

        var allGroupIds = user.GroupRoles
                              .Where(gr => gr.Group != null)
                              .Select(gr => gr.Group.Id)
                              .Distinct();

        if (ignoreGroupMembership)
        {
            if (requiredGroupPermissions != null && dbContext != null &&
                    requiredGroupPermissions.All(p => user.HasPermission<ApplicationPermission>(p, Guid.Empty)))
            {
                return dbContext.Groups.Select(g => g.Id).ToList();
            }

        }

        foreach (var groupId in allGroupIds)
        {
            var hasStandard = standardPermissions == null || !standardPermissions.Any() ||
                              standardPermissions.All(p =>
                              user.HasPermission<GroupPermission>(p, groupId) ||
                                      (user.GroupRoles.Any(gr => gr.Group.Id == groupId) &&
                                       user.HasPermission<ApplicationPermission>(p, Guid.Empty))); //ignore groupOwner

            if (!hasStandard)
                continue;

            var hasRequired = requiredGroupPermissions != null && requiredGroupPermissions.Any()
                ? requiredGroupPermissions.All(p =>
                        user.HasPermission<GroupPermission>(p, groupId) ||
                        (user.GroupRoles.Any(gr => gr.Group.Id == groupId) &&
                         user.HasPermission<ApplicationPermission>(p, Guid.Empty))) //ignore groupOwner
                    : true;


            if (hasRequired || includeSelfMembership)
            {
                resultGroupIds.Add(groupId);
            }
        }

        return resultGroupIds.ToList();
    }

}
