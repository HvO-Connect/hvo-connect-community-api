using API;
using API.Data;
using HVO.Domain.Data;
using Microsoft.EntityFrameworkCore;

public static class HierarchyPathHelper
{
    public static async Task<List<Guid>> GetPathUpToUpperMostParent(
        ApplicationDbContext db,
        UserEntity user,
        Guid startGroupId,
        string requiredPermission = PermissionIdentifiers.EditHierarchy,
        bool includeStart = false,
        bool includeArchivedGroups = false,
        CancellationToken ct = default)
    {
        HashSet<Guid>? allowed = null;
        if (!includeArchivedGroups)
        {
            allowed = await db.Groups.AsNoTracking()
                .Where(g => !g.IsArchived)
                .Select(g => g.Id)
                .ToHashSetAsync(ct);

            // Stops if the start group is archived.
            if (!allowed.Contains(startGroupId))
                return includeStart && HasRequiredOnGroup(startGroupId) ? new List<Guid> { startGroupId } : new List<Guid>();
        }
       
        // Searches upwards for the nearest parent group with the right and returns the path to it.

        bool HasRequiredOnGroup(Guid gid) =>
            user.HasPermission<GroupPermission>(requiredPermission, gid) ||
            (user.GroupRoles.Any(gr => gr.Group != null && gr.Group.Id == gid) &&
             user.HasPermission<ApplicationPermission>(requiredPermission, Guid.Empty));

        async Task<List<Guid>> GetParentsAsync(Guid childId)
        {
            var q = db.GroupParentChildLinks.AsNoTracking().Where(l => l.ChildId == childId);
            if (!includeArchivedGroups)
                q = q.Where(l => allowed!.Contains(l.ParentId) && allowed!.Contains(l.ChildId));

            return await q.Select(l => l.ParentId).Distinct().ToListAsync(ct);
        }

        var visited = new HashSet<Guid> { startGroupId };
        var parentOf = new Dictionary<Guid, Guid>();
        var q = new Queue<Guid>();

        var firstParents = await GetParentsAsync(startGroupId);
        foreach (var p in firstParents)
        {
            if (visited.Add(p))
            {
                parentOf[p] = startGroupId;
                q.Enqueue(p);
            }
        }

        Guid? foundAncestor = null;
        while (q.Count > 0)
        {
            var node = q.Dequeue();
            if (HasRequiredOnGroup(node))
            {
                foundAncestor = node;
                break;
            }

            var parents = await GetParentsAsync(node);
            foreach (var p in parents)
            {
                if (visited.Add(p))
                {
                    parentOf[p] = node;
                    q.Enqueue(p);
                }
            }
        }

        if (foundAncestor is null)
            return includeStart && HasRequiredOnGroup(startGroupId) ? new List<Guid> { startGroupId } : new List<Guid>();

        var rev = new List<Guid>();
        var cur = foundAncestor.Value;
        while (true)
        {
            rev.Add(cur);
            if (parentOf.TryGetValue(cur, out var child) && child == startGroupId)
                break;
            if (!parentOf.TryGetValue(cur, out cur))
                break;
        }

        // The start group is part of the result if a parent group was found or the user has the right in the group
        // itself.
        if (includeStart && (foundAncestor != null || HasRequiredOnGroup(startGroupId)))
            rev.Add(startGroupId);

        rev.Reverse();
        return rev;
    }
}
