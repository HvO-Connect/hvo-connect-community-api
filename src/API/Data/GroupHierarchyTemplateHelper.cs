using Microsoft.EntityFrameworkCore;

namespace API.Data;

public sealed record HierarchyTemplateDTO(
    Guid ParentId,
    Guid ChildId,
    string[] AllowedEvaluate,
    string[] AllowedView
);

public static class GroupHierarchyTemplateHelper
{
    public static async Task<IReadOnlyList<HierarchyTemplateDTO>> GetHierarchyTemplates(
        ApplicationDbContext db,
        Guid childId,
        Guid? parentId = null,
        CancellationToken ct = default)
    {
        var baseQuery = db.GroupParentChildLinks
            .AsNoTracking()
            .Where(l => l.ChildId == childId);

        if (parentId.HasValue)
            baseQuery = baseQuery.Where(l => l.ParentId == parentId.Value);

        var rows = await baseQuery
            .Select(l => new
            {
                l.ParentId,
                l.ChildId,
                l.AllowedTemplateIdsToEvaluate,
                l.AllowedTemplateIdsToView
            })
            .ToListAsync(ct);

        return rows.Select(l => new HierarchyTemplateDTO(
                l.ParentId,
                l.ChildId,
                (l.AllowedTemplateIdsToEvaluate ?? new List<string>())
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Distinct(StringComparer.Ordinal)
                    .ToArray(),
                (l.AllowedTemplateIdsToView ?? new List<string>())
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Distinct(StringComparer.Ordinal)
                    .ToArray()
            ))
            .ToList();
    }

    public static Task<IReadOnlyList<HierarchyTemplateDTO>> GetLinksForChild(
        ApplicationDbContext db,
        Guid childId,
        CancellationToken ct = default)
        => GetHierarchyTemplates(db, childId, parentId: null, ct);

    public static Task<IReadOnlyList<HierarchyTemplateDTO>> GetLinkForSpecificParent(
        ApplicationDbContext db,
        Guid childId,
        Guid parentId,
        CancellationToken ct = default)
        => GetHierarchyTemplates(db, childId, parentId, ct);

    public static async Task<(HashSet<string> Eval, HashSet<string> View)> GetEffectiveAllowedForChild(
        ApplicationDbContext db,
        Guid childId,
        string combineMode = "union",
        CancellationToken ct = default)
    {
        var links = await GetLinksForChild(db, childId, ct);

        var evalSets = links.Select(l => l.AllowedEvaluate.ToHashSet(StringComparer.Ordinal)).ToList();
        var viewSets = links.Select(l => l.AllowedView.ToHashSet(StringComparer.Ordinal)).ToList();

        HashSet<string> Combine(List<HashSet<string>> sets)
        {
            if (sets.Count == 0) return new(StringComparer.Ordinal);

            if (combineMode.Equals("intersection", StringComparison.OrdinalIgnoreCase))
            {
                var acc = new HashSet<string>(sets[0], StringComparer.Ordinal);
                for (int i = 1; i < sets.Count; i++) acc.IntersectWith(sets[i]);
                return acc;
            }

            var union = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in sets) union.UnionWith(s);
            return union;
        }

        return (Eval: Combine(evalSets), View: Combine(viewSets));
    }
}
