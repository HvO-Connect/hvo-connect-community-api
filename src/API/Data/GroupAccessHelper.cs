using HVO.Domain.Data;
using Microsoft.EntityFrameworkCore;

namespace API.Data;

public static class GroupAccessHelper
{
    // Returns the groups in which the user has the rights. Owning a group does not give rights here.
    public static List<Guid> GetAuthorizedGroupIds(
        UserEntity user,
        ApplicationDbContext? dbContext = null,
        IEnumerable<string>? standardPermissions = null,
        IEnumerable<string>? requiredGroupPermissions = null,
        bool includeArchivedGroups = false,

        bool includeSelfMembership = false,
        bool ignoreGroupMembership = false,

        bool observeParentsAndAdd = false, // From the group to its subgroups
        IEnumerable<string>? copyPermissionToChilds = null, // This right is passed on to all subgroups.
        bool observeHierarchyAndAdd = false, // From the group to its parent groups
        Guid? pathFromGroupId = null,
        bool includeStartGroupInResult = false)
    {
        var resultGroupIds = new HashSet<Guid>();

        var hasStandardCache = new Dictionary<Guid, bool>();
        var hasRequiredCache = new Dictionary<Guid, bool>();

        var notArchivedIds = dbContext != null && !includeArchivedGroups
            ? dbContext.Groups.AsNoTracking().Where(g => !g.IsArchived).Select(g => g.Id).ToHashSet()
            : null;

        var allGroupIds = user.GroupRoles
                              .Where(gr => gr.Group != null)
                              .Select(gr => gr.Group.Id)
                              .Distinct();

        var finalGroupIds = (notArchivedIds != null)
            ? allGroupIds.Where(notArchivedIds.Contains)
            : allGroupIds;

        if (ignoreGroupMembership)
        {
            if (requiredGroupPermissions != null && dbContext != null &&
                    requiredGroupPermissions.All(p => user.HasPermission<ApplicationPermission>(p, Guid.Empty)))
            {
                return dbContext.Groups.Where(g => includeArchivedGroups || !g.IsArchived).Select(g => g.Id).ToList();
            }

        }

        foreach (var groupId in finalGroupIds)
        {
            var hasStandard = standardPermissions == null || !standardPermissions.Any() ||
                              standardPermissions.All(p =>
                              user.HasPermission<GroupPermission>(p, groupId) ||
                                      (user.GroupRoles.Any(gr => gr.Group.Id == groupId) &&
                                       user.HasPermission<ApplicationPermission>(p, Guid.Empty))); // Without a group, so that only the global rights count

            hasStandardCache[groupId] = hasStandard;

            var hasRequired = requiredGroupPermissions != null && requiredGroupPermissions.Any()
                ? requiredGroupPermissions.All(p =>
                        user.HasPermission<GroupPermission>(p, groupId) ||
                        (user.GroupRoles.Any(gr => gr.Group.Id == groupId) &&
                         user.HasPermission<ApplicationPermission>(p, Guid.Empty)))
                    : true;

            hasRequiredCache[groupId] = hasRequired;

            if (hasStandard && (hasRequired || includeSelfMembership))
            {
                resultGroupIds.Add(groupId);
            }
        }
        // Also adds the subgroups of every group in which the user has EditHierarchy or the given right.
        if (observeParentsAndAdd && dbContext != null)
        {
            var allowedNodes = notArchivedIds; // Not archived

            var edges = dbContext.GroupParentChildLinks // Both groups must not be archived.
                .AsNoTracking()
                .Select(l => new { l.ParentId, l.ChildId })
                .Where(e => includeArchivedGroups
                        || (allowedNodes!.Contains(e.ParentId) && allowedNodes.Contains(e.ChildId)))
                .ToList();

            var childrenByParent = edges
                .GroupBy(e => e.ParentId)
                .ToDictionary(g => g.Key, g => g.Select(x => x.ChildId).Distinct().ToList());

            bool HasApp(string perm) => user.HasPermission<ApplicationPermission>(perm, Guid.Empty);
            bool HasGroup(string perm, Guid gid) => user.HasPermission<GroupPermission>(perm, gid);
            bool HasOnGroup(string perm, Guid gid) =>
                HasGroup(perm, gid) || (finalGroupIds.Contains(gid) && HasApp(perm));

            var copyPerms = (copyPermissionToChilds != null && copyPermissionToChilds.Any())
                ? copyPermissionToChilds
                : new[] { PermissionIdentifiers.EditHierarchy };

            bool CanCopyToChildren(Guid gid) => copyPerms.Any(p => HasOnGroup(p, gid));

            foreach (var group in finalGroupIds)
            {
                if (!CanCopyToChildren(group)) // Checks whether the rights apply to the subgroups.
                    continue;

                if (!includeArchivedGroups && allowedNodes != null && !allowedNodes.Contains(group)) // Stops at archived groups.
                    continue;

                // Checks the rights in this group.
                bool hasStandard = (standardPermissions == null || !standardPermissions.Any())
                ? true
                : hasStandardCache.GetValueOrDefault(group);

                bool hasRequired = (requiredGroupPermissions == null || !requiredGroupPermissions.Any())
                    ? true
                    : hasRequiredCache.GetValueOrDefault(group);

                if (!hasStandard && !includeSelfMembership)
                    continue;

                var q = new Queue<Guid>();
                var visited = new HashSet<Guid> { group };

                if (childrenByParent.TryGetValue(group, out var kids))
                    foreach (var k in kids)
                        if (visited.Add(k))
                            q.Enqueue(k);

                while (q.Count > 0)
                {
                    var cur = q.Dequeue();

                    if (includeArchivedGroups || allowedNodes == null || allowedNodes.Contains(cur))
                    {
                        if (hasStandard && (hasRequired || includeSelfMembership))
                            resultGroupIds.Add(cur);
                    }

                    if (childrenByParent.TryGetValue(cur, out var moreKids))
                    {
                        foreach (var c in moreKids)
                            if (visited.Add(c))
                                q.Enqueue(c);
                    }
                }
            }
        }

        // Adds the groups on the path to every parent group in which the user has EditHierarchy.
        if (observeHierarchyAndAdd && pathFromGroupId.HasValue && dbContext != null)
        {
            var pathIds = HierarchyPathHelper.GetPathUpToUpperMostParent(
                dbContext,
                user,
                pathFromGroupId.Value,
                requiredPermission: PermissionIdentifiers.EditHierarchy,
                includeStart: includeStartGroupInResult
            ).GetAwaiter().GetResult();

            foreach (var group in pathIds)
                resultGroupIds.Add(group);
        }

        return (notArchivedIds == null || includeArchivedGroups)
            ? resultGroupIds.ToList()
            : resultGroupIds.Where(notArchivedIds.Contains).ToList();
    }

    public static List<Guid> GetStatisticGroupIds(
        UserEntity user,
        ApplicationDbContext dbContext,
        bool includeChildGroups)
    {
        return GetAuthorizedGroupIds(
            user,
            dbContext: dbContext,
            requiredGroupPermissions: new[] { PermissionIdentifiers.ReadStatistics },
            observeParentsAndAdd: includeChildGroups,
            copyPermissionToChilds: new[] { PermissionIdentifiers.ReadChildGroupStatistics },
            includeArchivedGroups: true);
    }

    public static bool IsAuthorizedForGroup(
    UserEntity user,
    Guid groupId,
    ApplicationDbContext? dbContext = null,
    IEnumerable<string>? standardPermissions = null,
    IEnumerable<string>? requiredGroupPermissions = null,
    bool includeArchivedGroups = false)
    {
        if (dbContext != null && !includeArchivedGroups)
        {
            var isArchived = dbContext.Groups
                .AsNoTracking()
                .Where(g => g.Id == groupId)
                .Select(g => g.IsArchived)
                .FirstOrDefault();

            if (isArchived) return false;
        }

        bool IsMemberOfGroup() => user.GroupRoles.Any(gr => gr.Group?.Id == groupId);

        bool HasApp(string p) => user.HasPermission<ApplicationPermission>(p, Guid.Empty);
        bool HasGroup(string p) => user.HasPermission<GroupPermission>(p, groupId);

        bool HasOnGroup(string p)
            => HasGroup(p) || (IsMemberOfGroup() && HasApp(p));

        bool HasAnyPermissionConfigured() =>
            (standardPermissions != null && standardPermissions.Any()) ||
            (requiredGroupPermissions != null && requiredGroupPermissions.Any());

        bool Satisfies(IEnumerable<string>? perms)
            => perms == null || !perms.Any() || perms.All(HasOnGroup);

        if (!HasAnyPermissionConfigured())
            return IsMemberOfGroup();

        var stdOk = Satisfies(standardPermissions);
        if (!stdOk)
            return false;

        var reqOk = Satisfies(requiredGroupPermissions);
        return reqOk;
    }

    // Returns all parent groups, without the start group. A group normally has one parent, but several also work.
    public static async Task<HashSet<Guid>> GetAncestorGroupIds(
        ApplicationDbContext dbContext,
        Guid startGroupId,
        bool includeArchivedGroups = false,
        CancellationToken ct = default)
    {
        HashSet<Guid>? allowedNodes = null;
        if (!includeArchivedGroups)
        {
            allowedNodes = await dbContext.Groups.AsNoTracking()
                .Where(g => !g.IsArchived)
                .Select(g => g.Id)
                .ToHashSetAsync(ct);

            if (!allowedNodes.Contains(startGroupId))
                return new HashSet<Guid>();
        }

        var edgesQuery = dbContext.GroupParentChildLinks
            .AsNoTracking()
            .Select(l => new { l.ParentId, l.ChildId });

        if (!includeArchivedGroups)
        {
            edgesQuery = edgesQuery.Where(e => allowedNodes!.Contains(e.ParentId) &&
                                            allowedNodes!.Contains(e.ChildId));
        }

        var edges = await edgesQuery.ToListAsync(ct);
        var parentsByChild = edges
            .GroupBy(e => e.ChildId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.ParentId).ToList());

        var ancestors = new HashSet<Guid>();
        var visited = new HashSet<Guid> { startGroupId };
        var q = new Queue<Guid>();
        q.Enqueue(startGroupId);

        while (q.Count > 0)
        {
            var cur = q.Dequeue();
            if (!parentsByChild.TryGetValue(cur, out var parents)) continue;

            foreach (var p in parents)
            {
                if (ancestors.Add(p) && visited.Add(p))
                    q.Enqueue(p);
            }
        }

        return ancestors;
    }

    public static async Task<List<(Guid ParentId, Guid ChildId)>> GetDescendantParentChildLinks(
        ApplicationDbContext dbContext,
        Guid startGroupId,
        bool includeArchivedGroups = false,
        CancellationToken ct = default)
    {
        HashSet<Guid>? allowedNodes = null;
        if (!includeArchivedGroups)
        {
            allowedNodes = await dbContext.Groups.AsNoTracking()
                .Where(g => !g.IsArchived)
                .Select(g => g.Id)
                .ToHashSetAsync(ct);

            // Stops if the start group is archived.
            if (!allowedNodes.Contains(startGroupId))
                return new List<(Guid ParentId, Guid ChildId)>();
        }

        // Both groups must not be archived.
        var edgesQuery = dbContext.GroupParentChildLinks
            .AsNoTracking()
            .Select(l => new { l.ParentId, l.ChildId });

        if (!includeArchivedGroups)
        {
            edgesQuery = edgesQuery.Where(e => allowedNodes!.Contains(e.ParentId) &&
                                            allowedNodes!.Contains(e.ChildId));
        }

        var edges = await edgesQuery.ToListAsync(ct);

        var childrenByParent = edges
            .GroupBy(e => e.ParentId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.ChildId).ToList());

        var visited = new HashSet<Guid> { startGroupId };
        var q = new Queue<Guid>();
        q.Enqueue(startGroupId);

        var result = new List<(Guid ParentId, Guid ChildId)>();

        while (q.Count > 0)
        {
            var cur = q.Dequeue();
            if (!childrenByParent.TryGetValue(cur, out var kids)) continue;

            foreach (var k in kids)
            {
                result.Add((cur, k));
                if (visited.Add(k)) q.Enqueue(k);
            }
        }

        return result;
    }

    // Returns all subgroups that are connected to the start groups through links that share the template.
    public static async Task<HashSet<Guid>> GetReachableChildrenByViewTemplateAsync(
        ApplicationDbContext dbContext,
        IEnumerable<Guid> startParentIds,
        string templateId,
        bool includeArchivedGroups = false,
        CancellationToken ct = default)
    {
        var parents = startParentIds?.ToArray() ?? Array.Empty<Guid>();
        var result = new HashSet<Guid>();
        if (parents.Length == 0 || string.IsNullOrWhiteSpace(templateId))
            return result;

        HashSet<Guid>? allowedNodes = null;
        if (!includeArchivedGroups)
        {
            allowedNodes = await dbContext.Groups.AsNoTracking()
                .Where(g => !g.IsArchived)
                .Select(g => g.Id)
                .ToHashSetAsync(ct);

            if (!parents.Any(p => allowedNodes.Contains(p)))
                return result;
        }

        var edgesQuery = dbContext.GroupParentChildLinks.AsNoTracking()
            .Select(l => new { l.ParentId, l.ChildId, View = l.AllowedTemplateIdsToView });

        if (!includeArchivedGroups && allowedNodes != null)
        {
            edgesQuery = edgesQuery.Where(e => allowedNodes.Contains(e.ParentId) && allowedNodes.Contains(e.ChildId));
        }

        var raw = await edgesQuery.ToListAsync(ct);

        var childrenByParent = raw
            .Where(e => e.View != null && e.View.Contains(templateId, StringComparer.Ordinal))
            .GroupBy(e => e.ParentId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.ChildId).Distinct().ToList());

        // A start group can also be below another start group. Then it must be part of the result.
        var visited = new HashSet<Guid>(parents);
        var q = new Queue<Guid>(parents);

        while (q.Count > 0)
        {
            var cur = q.Dequeue();
            if (!childrenByParent.TryGetValue(cur, out var kids)) continue;
            foreach (var k in kids)
            {
                result.Add(k);
                if (visited.Add(k))
                    q.Enqueue(k);
            }
        }

        return result;
    }

    // Returns the groups that decide which protocols a user may see. Used for the protocols and for the group filter,
    // so that both match.
    public static (HashSet<Guid> MemberGroups, HashSet<Guid> ReadProtocols, HashSet<Guid> ReadGroupProtocols, HashSet<Guid> ReadChildGroupProtocols) GetProtocolAccessGroups(
        UserEntity user,
        ApplicationDbContext dbContext)
    {
        var memberGroups = user.GroupRoles.Select(gr => gr.Group.Id).ToHashSet();

        var readProtocols = GetAuthorizedGroupIds(
            user,
            standardPermissions: new[] { PermissionIdentifiers.ReadProtocols },
            dbContext: dbContext
        ).ToHashSet();

        var readGroupProtocols = GetAuthorizedGroupIds(
            user,
            standardPermissions: new[] { PermissionIdentifiers.ReadProtocols },
            requiredGroupPermissions: new[] { PermissionIdentifiers.ReadGroupProtocols },
            dbContext: dbContext
        ).ToHashSet();

        var readChildGroupProtocols = GetAuthorizedGroupIds(
            user,
            standardPermissions: new[] { PermissionIdentifiers.ReadProtocols },
            requiredGroupPermissions: new[] { PermissionIdentifiers.ReadChildGroupProtocols },
            dbContext: dbContext,
            observeParentsAndAdd: true,
            copyPermissionToChilds: new[] { PermissionIdentifiers.ReadChildGroupProtocols }
        ).ToHashSet();

        return (memberGroups, readProtocols, readGroupProtocols, readChildGroupProtocols);
    }
}
