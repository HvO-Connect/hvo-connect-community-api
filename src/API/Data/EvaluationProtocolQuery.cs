using HVO.Domain;
using Microsoft.EntityFrameworkCore;
using OpenSearch.Client;

namespace API.Data;

// The protocols that a user may evaluate. "Protokolle bewerten" and the dashboard use the same query.
public static class EvaluationProtocolQuery
{
    public static async Task<List<Func<QueryContainerDescriptor<ProtocolOwner>, QueryContainer>>> BuildShouldClausesAsync(
        IOpenSearchClient osClient,
        ApplicationDbContext dbContext,
        EvaluationAuthorization evalAuth,
        CancellationToken ct)
    {
        var directManageGroups = evalAuth.DirectManageGroups ?? new HashSet<Guid>();
        var parentsWithChildAccess = evalAuth.ParentsWithChildAccess ?? new HashSet<Guid>();

        var shouldClauses = new List<Func<QueryContainerDescriptor<ProtocolOwner>, QueryContainer>>();

        if (directManageGroups.Any())
        {
            // Only the templates of these groups
            var groupIdStrings = directManageGroups.Select(g => g.ToString()).ToArray();

            var templateResp = await osClient.SearchAsync<TemplateOwner>(s => s
                .Index("templates")
                .Size(10000)
                .Query(q => q.Terms(t => t.Field("groupID.keyword").Terms(groupIdStrings))),
                ct);

            if (templateResp != null && templateResp.IsValid && templateResp.Hits.Any())
            {
                var templatesByGroup = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                foreach (var hit in templateResp.Hits)
                {
                    var to = hit.Source;
                    if (to?.groupID == null) continue;
                    foreach (var gid in to.groupID)
                    {
                        if (!groupIdStrings.Contains(gid, StringComparer.Ordinal)) continue;
                        if (!templatesByGroup.TryGetValue(gid, out var list))
                        {
                            list = new List<string>();
                            templatesByGroup[gid] = list;
                        }
                        if (!string.IsNullOrWhiteSpace(to.Id) && !list.Contains(to.Id, StringComparer.Ordinal))
                            list.Add(to.Id);
                    }
                }

                // Protocols of a group with a template of the same group
                foreach (var kv in templatesByGroup)
                {
                    var group = kv.Key;
                    var tids = kv.Value.Distinct(StringComparer.Ordinal).ToArray();
                    if (tids.Length == 0) continue;

                    shouldClauses.Add(sh => sh.Bool(bb => bb.Filter(
                        f => f.Term(t => t.Field(p => p.groupID).Value(group)),
                        f => f.Terms(t => t.Field(p => p.ProtocolModel.Id).Terms(tids))
                    )));
                }
            }

            var childLinks = await dbContext.GroupParentChildLinks
                .AsNoTracking()
                .Where(l => directManageGroups.Contains(l.ChildId))
                .Select(l => new { l.ChildId, l.AllowedTemplateIdsToEvaluate })
                .ToListAsync(ct);

            var templateIds = childLinks
                .SelectMany(l => l.AllowedTemplateIdsToEvaluate ?? Enumerable.Empty<string>())
                .Select(t => t?.Trim())
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Distinct()
                .ToList();

            foreach (var templateId in templateIds)
            {
                var childArray = childLinks
                    .Where(l => l.AllowedTemplateIdsToEvaluate != null && l.AllowedTemplateIdsToEvaluate.Contains(templateId, StringComparer.Ordinal))
                    .Select(l => l.ChildId)
                    .Distinct()
                    .ToArray();

                if (childArray.Length == 0) continue;

                shouldClauses.Add(sh => sh.Bool(bb => bb.Filter(
                    f => f.Terms(t => t.Field(p => p.groupID).Terms(childArray)),
                    f => f.Term(t => t.Field(p => p.ProtocolModel.Id).Value(templateId))
                )));
            }
        }

        if (parentsWithChildAccess.Any())
        {
            var parentLinks = await dbContext.GroupParentChildLinks
                .AsNoTracking()
                .Where(l => parentsWithChildAccess.Contains(l.ParentId))
                .Select(l => new { l.ChildId, l.AllowedTemplateIdsToView })
                .ToListAsync(ct);

            var templateIds = parentLinks
                .SelectMany(l => l.AllowedTemplateIdsToView ?? Enumerable.Empty<string>())
                .Select(t => t?.Trim())
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Distinct()
                .ToList();

            foreach (var templateId in templateIds)
            {
                var reachable = await GroupAccessHelper.GetReachableChildrenByViewTemplateAsync(dbContext, parentsWithChildAccess, templateId!, includeArchivedGroups: false, ct: ct);
                if (reachable == null || reachable.Count == 0) continue;

                var reachableArray = reachable.ToArray();
                shouldClauses.Add(sh => sh.Bool(bb => bb.Filter(
                    f => f.Terms(t => t.Field(p => p.groupID).Terms(reachableArray)),
                    f => f.Term(t => t.Field(p => p.ProtocolModel.Id).Value(templateId))
                )));
            }
        }

        return shouldClauses;
    }
}
