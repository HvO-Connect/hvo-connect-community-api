using Microsoft.EntityFrameworkCore;

namespace API.Data;

public class EvaluationAuthorization
{
    public HashSet<Guid> DirectManageGroups { get; set; } = new();
    public HashSet<Guid> ParentsWithChildAccess { get; set; } = new();
    public HashSet<Guid> DirectDownloadableOwnGroups { get; set; } = new();
    private readonly ApplicationDbContext _dbContext;
    internal EvaluationAuthorization(ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<bool> IsAllowedAsync(string templateId, IReadOnlyCollection<Guid> childGroupIds, CancellationToken ct = default)
    {
        if (childGroupIds == null || childGroupIds.Count == 0) return false;

        if (childGroupIds.All(DirectManageGroups.Contains)) return true;

        // Access through a parent group
        if (ParentsWithChildAccess.Any())
        {
            // All groups must be connected to the parent group through links that share the template.
            var reachable = await GroupAccessHelper.GetReachableChildrenByViewTemplateAsync(_dbContext, ParentsWithChildAccess, templateId, includeArchivedGroups: false, ct: ct);
            if (childGroupIds.All(cid => DirectManageGroups.Contains(cid) || reachable.Contains(cid)))
                return true;
        }

        return false;
    }

    public async Task<bool> IsAllowedForChildAsync(string templateId, IReadOnlyCollection<Guid> childGroupIds, CancellationToken ct = default)
    {
        if (childGroupIds == null || childGroupIds.Count == 0) return false;

        if (!childGroupIds.All(DirectManageGroups.Contains))
            return false;

        // Access through the group itself. A group without a parent group is always allowed.
        // Otherwise one parent group must allow the evaluation of the template.

        var links = await _dbContext.GroupParentChildLinks
            .AsNoTracking()
            .Where(l => childGroupIds.Contains(l.ChildId))
            .Select(l => new { l.ChildId, EvalIds = l.AllowedTemplateIdsToEvaluate })
            .ToListAsync(ct);


        var childrenWithLinks = links.Select(l => l.ChildId).ToHashSet();

        var evalByChild = links
            .GroupBy(l => l.ChildId)
            .ToDictionary(g => g.Key, g => g.SelectMany(x => x.EvalIds ?? Enumerable.Empty<string>())
                .Select(s => s?.Trim())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToHashSet(StringComparer.Ordinal));

        foreach (var cid in childGroupIds)
        {
            // No parent group
            if (!childrenWithLinks.Contains(cid))
                continue;

            evalByChild.TryGetValue(cid, out var evalSet);
            if (evalSet == null || !evalSet.Contains(templateId))
                return false;
        }

        return true;
    }
}

public class EvaluationAuthorizationService
{
    private readonly ApplicationDbContext _dbContext;

    public EvaluationAuthorizationService(ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<EvaluationAuthorization> BuildForUserAsync(
        UserEntity user)
    {
        var auth = new EvaluationAuthorization(_dbContext);

        auth.DirectManageGroups = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: _dbContext,
            standardPermissions: new[] { HVO.Domain.Data.PermissionIdentifiers.ManageProtocols }
        ).ToHashSet();

        auth.ParentsWithChildAccess = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: _dbContext,
            standardPermissions: new[] { HVO.Domain.Data.PermissionIdentifiers.ManageChildGroupProtocols }
        ).ToHashSet();

        auth.DirectDownloadableOwnGroups = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: _dbContext,
            standardPermissions: new[] { HVO.Domain.Data.PermissionIdentifiers.DownloadOwnProtocols }
        ).ToHashSet();

        return auth;
    }
}
