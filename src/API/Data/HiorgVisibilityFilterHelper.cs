using Microsoft.EntityFrameworkCore;
namespace API.Data;
public static class HiorgVisibilityFilterHelper
{
    private static bool HasAdvancedHiorgPermissions(UserEntity user)
    {
        if (user.HiOrgPermissions == null || user.HiOrgPermissions.Count == 0)
        {
            return false;
        }

        var advancedPermissions = new HashSet<string>(StringComparer.Ordinal)
        {
            "mitarbeiter",
            "admin"
        };

        return user.HiOrgPermissions.Any(perm => advancedPermissions.Contains(perm));
    }

    public static async Task<HashSet<Guid>> GetVisibleUserIdsAsync(
        UserEntity loggedInUser,
        ApplicationDbContext dbContext,
        IEnumerable<UserEntity> usersToFilter)
    {
        if (loggedInUser.HiorgGroupNames == null || loggedInUser.HiorgGroupNames.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var groupNamesToCheck = new HashSet<string>(loggedInUser.HiorgGroupNames, StringComparer.OrdinalIgnoreCase);
        var visibilitySettings = await dbContext.HiorgGroupVisibilities
            .AsNoTracking()
            .Where(v => groupNamesToCheck.Contains(v.Name))
            .ToListAsync();

        var groupVisibilityMap = new Dictionary<string, (bool Basic, bool Advanced)>(StringComparer.OrdinalIgnoreCase);
        foreach (var setting in visibilitySettings)
        {
            groupVisibilityMap[setting.Name] = (setting.CannotSeeOtherGroups, setting.CannotSeeOtherGroupsEvenWithAdvancedPermissions);
        }

        bool loggedInUserHasAdvancedPermissions = HasAdvancedHiorgPermissions(loggedInUser);

        var visibleUserIds = new HashSet<Guid>();
        foreach (var user in usersToFilter)
        {
            if (user.HiorgGroupNames == null || user.HiorgGroupNames.Count == 0)
            {
                continue;
            }

            if (IsUserVisibleViaSharedGroups(user, loggedInUser, groupVisibilityMap, loggedInUserHasAdvancedPermissions))
            {
                visibleUserIds.Add(user.Id);
            }
        }

        return visibleUserIds;
    }

    private static bool IsUserVisibleViaSharedGroups(
        UserEntity targetUser,
        UserEntity loggedInUser,
        Dictionary<string, (bool Basic, bool Advanced)> groupVisibilityMap,
        bool loggedInUserHasAdvancedPermissions)
    {
        var loggedInUserGroupSet = new HashSet<string>(loggedInUser.HiorgGroupNames, StringComparer.OrdinalIgnoreCase);
        var sharedGroups = targetUser.HiorgGroupNames
            .Where(g => loggedInUserGroupSet.Contains(g))
            .ToList();

        if (sharedGroups.Count == 0)
        {
            return false;
        }

        // One group that allows it is enough.
        foreach (var sharedGroup in sharedGroups)
        {
            if (!groupVisibilityMap.TryGetValue(sharedGroup, out var flags))
            {
                // A group without settings allows it.
                return true;
            }

            // Both off: visible
            if (!flags.Basic && !flags.Advanced)
            {
                return true;
            }

            // Only the basic setting is on: visible for users with advanced rights
            if (flags.Basic && !flags.Advanced && loggedInUserHasAdvancedPermissions)
            {
                return true;
            }
        }

        return false;
    }

    public static IEnumerable<UserEntity> FilterByHiorgVisibility(
        UserEntity loggedInUser,
        IEnumerable<HiorgGroupVisibility> visibilitySettings,
        IEnumerable<UserEntity> usersToFilter)
    {
        if (loggedInUser.HiorgGroupNames == null || loggedInUser.HiorgGroupNames.Count == 0)
        {
            return Enumerable.Empty<UserEntity>();
        }

        var groupVisibilityMap = new Dictionary<string, (bool Basic, bool Advanced)>(StringComparer.OrdinalIgnoreCase);
        foreach (var setting in visibilitySettings)
        {
            groupVisibilityMap[setting.Name] = (setting.CannotSeeOtherGroups, setting.CannotSeeOtherGroupsEvenWithAdvancedPermissions);
        }

        bool loggedInUserHasAdvancedPermissions = HasAdvancedHiorgPermissions(loggedInUser);

        return usersToFilter
            .Where(user => user.HiorgGroupNames != null && user.HiorgGroupNames.Count > 0 &&
                          IsUserVisibleViaSharedGroups(user, loggedInUser, groupVisibilityMap, loggedInUserHasAdvancedPermissions))
            .ToList();
    }
}
