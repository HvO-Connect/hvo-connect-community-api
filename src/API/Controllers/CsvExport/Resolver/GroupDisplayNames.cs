using API.Controllers.CsvExport.Writer;
using API.Data;
using Microsoft.EntityFrameworkCore;

namespace API.Controllers.CsvExport.Resolver;

// Makes groups with the same name distinguishable. Otherwise their files would get the same name.
public static class GroupDisplayNames
{
    public static async Task<Dictionary<Guid, string>> DisambiguateAsync(
        ApplicationDbContext dbContext,
        IReadOnlyDictionary<Guid, string> names,
        CancellationToken cancellationToken)
    {
        var duplicateIds = FindDuplicates(names);

        if (duplicateIds.Count == 0)
        {
            return names.ToDictionary(entry => entry.Key, entry => entry.Value);
        }

        var parentNames = await dbContext.GroupParentChildLinks
            .AsNoTracking()
            .Where(link => duplicateIds.Contains(link.ChildId))
            .Select(link => new { link.ChildId, ParentName = link.Parent.Name })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return Disambiguate(
            names,
            parentNames
                .GroupBy(link => link.ChildId)
                .ToDictionary(group => group.Key, group => group.First().ParentName));
    }

    // Groups with the same name also get the name of their parent group. If this is still not unique, a part of the
    // id is added.
    internal static Dictionary<Guid, string> Disambiguate(
        IReadOnlyDictionary<Guid, string> names,
        IReadOnlyDictionary<Guid, string> parentNames)
    {
        var result = names.ToDictionary(entry => entry.Key, entry => entry.Value);

        foreach (var id in FindDuplicates(names))
        {
            if (parentNames.TryGetValue(id, out var parentName) && !string.IsNullOrWhiteSpace(parentName))
            {
                result[id] = $"{names[id]} ({parentName})";
            }
        }

        foreach (var id in FindDuplicates(result))
        {
            result[id] = $"{result[id]} ({id.ToString("N")[..8]})";
        }

        return result;
    }

    // Compares the names like file names: without upper and lower case.
    private static HashSet<Guid> FindDuplicates(IReadOnlyDictionary<Guid, string> names)
    {
        return names
            .GroupBy(entry => CsvDocument.SanitizeFileName(entry.Value), StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .SelectMany(group => group.Select(entry => entry.Key))
            .ToHashSet();
    }
}
