using System.Text.Json;
using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Models.Results;
using API.Controllers.CsvExport.Resolver;
using HVO.Domain;
using HVO.Fields;

namespace API.Controllers.CsvExport.Evaluator;

// Adds up the helper hours of all protocols of a group. Also counts the different helpers and the hours of each
// helper.
public sealed class HelperHoursStatisticEvaluator
{
    private const string SupportedFieldType = "MultipleHelperHours";

    private readonly FieldResolver _fieldResolver;
    private readonly FieldValueResolver _fieldValueResolver;

    public HelperHoursStatisticEvaluator(
        FieldResolver fieldResolver,
        FieldValueResolver fieldValueResolver)
    {
        _fieldResolver = fieldResolver;
        _fieldValueResolver = fieldValueResolver;
    }

    public async Task<HelperHoursStatisticResult> EvaluateAsync(
        ProtocolGroupBucket bucket,
        string fieldId,
        StatisticResultMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bucket);
        ArgumentNullException.ThrowIfNull(metadata);

        var fieldDefinition = await _fieldResolver.ResolveAsync(
            bucket,
            fieldId,
            cancellationToken).ConfigureAwait(false);

        var resolvedValues = _fieldValueResolver.Resolve(
            bucket,
            fieldDefinition);

        return Evaluate(
            fieldDefinition,
            resolvedValues,
            metadata);
    }

    internal static HelperHoursStatisticResult Evaluate(
        ResolvedFieldDefinition field,
        IReadOnlyList<ResolvedFieldValue> values,
        StatisticResultMetadata metadata)
    {
        if (!string.Equals(field.FieldType, SupportedFieldType, StringComparison.Ordinal))
        {
            // The controller returns 400 for an ArgumentException, because the wrong field was selected.
            throw new ArgumentException(
                $"Die Helferstunden-Statistik ist nur für Helferstunden-Felder möglich, " +
                $"das Feld '{field.DisplayName}' hat den Typ '{field.FieldType}'.",
                nameof(field));
        }

        var entries = new List<HelperHoursEntry>();
        var helperKeys = new List<(HelperHoursEntry Entry, string Key, bool IsSystemUser)>();
        var protocolsWithEntries = 0;

        foreach (var value in values.OrderBy(v => v.ProtocolDate))
        {
            if (!value.FieldExists)
                continue;

            var protocolEntries = ParseEntries(value).ToList();
            if (protocolEntries.Count > 0)
                protocolsWithEntries++;

            foreach (var (entry, key, isSystemUser) in protocolEntries)
            {
                entries.Add(entry);
                if (entry.Status == HelperHoursEntryStatus.Counted)
                    helperKeys.Add((entry, key, isSystemUser));
            }
        }

        var perHelper = helperKeys
            .GroupBy(h => h.Key, StringComparer.Ordinal)
            .Select(g => new HelperHoursPerHelper(
                g.Key,
                // The last entered name, for example after a user was renamed
                g.Last().Entry.HelperName,
                g.First().IsSystemUser,
                g.Count(),
                g.Sum(h => h.Entry.Minutes ?? 0m)))
            .OrderByDescending(h => h.Minutes)
            .ThenBy(h => h.HelperName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var protocolsWithField = values.Count(v => v.FieldExists);

        return new HelperHoursStatisticResult
        {
            Metadata = metadata,
            FieldId = field.FieldId,
            FieldName = field.DisplayName,
            ProtocolsWithField = protocolsWithField,
            ProtocolsWithoutField = values.Count - protocolsWithField,
            ProtocolsWithEntries = protocolsWithEntries,
            ProtocolsWithoutEntries = protocolsWithField - protocolsWithEntries,
            EntriesCounted = helperKeys.Count,
            EntriesNotCounted = entries.Count - helperKeys.Count,
            TotalMinutes = helperKeys.Sum(h => h.Entry.Minutes ?? 0m),
            UnregisteredMinutes = helperKeys.Where(h => !h.IsSystemUser).Sum(h => h.Entry.Minutes ?? 0m),
            DistinctHelpers = perHelper.Count,
            PerHelper = perHelper,
            Entries = entries
        };
    }

    private static IEnumerable<(HelperHoursEntry Entry, string Key, bool IsSystemUser)> ParseEntries(ResolvedFieldValue value)
    {
        foreach (var raw in value.Values)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            MultipleHelperHoursEntry? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<MultipleHelperHoursEntry>(raw);
            }
            catch (JsonException)
            {
                parsed = null;
            }

            var name = parsed?.UserName?.Trim() ?? string.Empty;

            if (parsed is not null &&
                string.IsNullOrWhiteSpace(parsed.UserName) &&
                string.IsNullOrWhiteSpace(parsed.Start) &&
                string.IsNullOrWhiteSpace(parsed.End))
            {
                continue;
            }

            var isSystemUser = Guid.TryParse(parsed?.UserId, out var userId);
            var key = isSystemUser
                ? $"id:{userId:N}"
                : $"name:{name.ToLowerInvariant()}";

            if (parsed is null ||
                name.Length == 0 ||
                string.IsNullOrWhiteSpace(parsed.Start) ||
                string.IsNullOrWhiteSpace(parsed.End))
            {
                yield return (Entry(value, name, null, null, null, HelperHoursEntryStatus.Incomplete), key, isSystemUser);
                continue;
            }

            if (!LocalDateTimeParser.TryParseDateTimeLenient(parsed.Start, out var start) ||
                !LocalDateTimeParser.TryParseDateTimeLenient(parsed.End, out var end))
            {
                yield return (Entry(value, name, null, null, null, HelperHoursEntryStatus.InvalidTime), key, isSystemUser);
                continue;
            }

            var duration = LocalDateTimeParser.Duration(start, end);
            if (duration < TimeSpan.Zero)
            {
                yield return (Entry(value, name, start, end, null, HelperHoursEntryStatus.EndBeforeStart), key, isSystemUser);
                continue;
            }

            yield return (Entry(value, name, start, end, (decimal)duration.TotalMinutes, HelperHoursEntryStatus.Counted), key, isSystemUser);
        }
    }

    private static HelperHoursEntry Entry(
        ResolvedFieldValue value, string name, DateTime? start, DateTime? end, decimal? minutes, HelperHoursEntryStatus status) =>
        new(value.ProtocolId, value.ProtocolDate, name, start, end, minutes, status);
}
