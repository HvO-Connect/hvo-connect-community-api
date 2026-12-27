using System.Text.Json;
using API.Controllers.CsvExport.Math;
using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Models.Requests;
using API.Controllers.CsvExport.Models.Results;
using API.Controllers.CsvExport.Resolver;
using HVO.Domain;
using HVO.Fields;

namespace API.Controllers.CsvExport.Evaluator;

// Calculates the time between start and end for each protocol.
// Each point in time consists of a time field and a date field. The date of the protocol itself is never used.
// - Same date field for start and end, and the end is before the start: the end is on the next day.
// - Different date fields, and the end is before the start: this is an error and is not counted.
// - The change to and from daylight saving time is taken into account.
public sealed class DurationStatisticEvaluator
{
    private const string StatusTimesType = "StatusTimes";
    private const string AlarmAutofillType = "AlarmAutofill";
    private const string AlarmTimeValueType = "Alarmzeit";
    private const string StatusDateValueType = "Datum";

    internal static readonly IReadOnlySet<string> TimeFieldTypes =
        new HashSet<string>(StringComparer.Ordinal) { "Time", "DateTime", "Timestamp", AlarmAutofillType, StatusTimesType };

    internal static readonly IReadOnlySet<string> DateFieldTypes =
        new HashSet<string>(StringComparer.Ordinal) { "Date", "DateTime", "Timestamp", AlarmAutofillType, StatusTimesType };

    // Times of the status field. "Datum" is a date.
    internal static readonly IReadOnlySet<string> StatusTimeTypes =
        new HashSet<string>(StringComparer.Ordinal) { AlarmTimeValueType, "Status3", "Status4", "Status7", "Status8", "Einsatzende" };

    private readonly FieldResolver _fieldResolver;
    private readonly FieldValueResolver _fieldValueResolver;

    public DurationStatisticEvaluator(
        FieldResolver fieldResolver,
        FieldValueResolver fieldValueResolver)
    {
        _fieldResolver = fieldResolver;
        _fieldValueResolver = fieldValueResolver;
    }

    public async Task<DurationStatisticResult> EvaluateAsync(
        ProtocolGroupBucket bucket,
        DurationStatisticCsvRequest request,
        StatisticResultMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bucket);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);

        var fieldIds = new[]
            {
                request.Begin.TimeFieldId,
                request.Begin.DateFieldId,
                request.End.TimeFieldId,
                request.End.DateFieldId
            }
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var definitions = new Dictionary<string, ResolvedFieldDefinition>(StringComparer.Ordinal);
        var missingFieldIds = new List<string>();

        foreach (var fieldId in fieldIds)
        {
            try
            {
                definitions[fieldId] = await _fieldResolver.ResolveAsync(
                    bucket,
                    fieldId,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (KeyNotFoundException)
            {
                missingFieldIds.Add(fieldId);
            }
        }

        if (missingFieldIds.Count > 0)
        {
            throw new KeyNotFoundException(
                $"Die Felder mit den IDs {string.Join(", ", missingFieldIds.Select(id => $"'{id}'"))} " +
                "wurden in keiner der von dieser Gruppe im gewählten Zeitraum verwendeten " +
                "Protokollvorlagen-Versionen gefunden.");
        }

        var begin = CreatePoint(
            definitions[request.Begin.TimeFieldId],
            request.Begin.TimeStatus,
            definitions[request.Begin.DateFieldId],
            "Beginn");

        var end = CreatePoint(
            definitions[request.End.TimeFieldId],
            request.End.TimeStatus,
            definitions[request.End.DateFieldId],
            "Ende");

        var valuesByField = definitions.ToDictionary(
            entry => entry.Key,
            entry => _fieldValueResolver.Resolve(bucket, entry.Value),
            StringComparer.Ordinal);

        return Evaluate(begin, end, valuesByField, metadata);
    }

    internal static DurationPointDefinition CreatePoint(
        ResolvedFieldDefinition timeField,
        string? timeStatus,
        ResolvedFieldDefinition dateField,
        string pointName)
    {
        if (!TimeFieldTypes.Contains(timeField.FieldType))
        {
            throw new ArgumentException(
                $"{pointName}: Das Feld '{timeField.DisplayName}' (Typ '{timeField.FieldType}') " +
                "liefert keine Uhrzeit.",
                nameof(timeField));
        }

        if (!DateFieldTypes.Contains(dateField.FieldType))
        {
            throw new ArgumentException(
                $"{pointName}: Das Feld '{dateField.DisplayName}' (Typ '{dateField.FieldType}') " +
                "liefert kein Datum.",
                nameof(dateField));
        }

        var isStatusField = string.Equals(timeField.FieldType, StatusTimesType, StringComparison.Ordinal);

        if (isStatusField && (timeStatus is null || !StatusTimeTypes.Contains(timeStatus)))
        {
            throw new ArgumentException(
                $"{pointName}: Beim Statusfeld '{timeField.DisplayName}' muss ein Status gewählt werden " +
                $"({string.Join(", ", StatusTimeTypes)}).",
                nameof(timeStatus));
        }

        if (!isStatusField && !string.IsNullOrWhiteSpace(timeStatus))
        {
            throw new ArgumentException(
                $"{pointName}: Ein Status kann nur beim Statusfeld gewählt werden.",
                nameof(timeStatus));
        }

        return new DurationPointDefinition(
            timeField,
            isStatusField ? timeStatus : null,
            dateField);
    }

    internal static DurationStatisticResult Evaluate(
        DurationPointDefinition begin,
        DurationPointDefinition end,
        IReadOnlyDictionary<string, IReadOnlyList<ResolvedFieldValue>> valuesByField,
        StatisticResultMetadata metadata)
    {
        var lookup = valuesByField.ToDictionary(
            entry => entry.Key,
            entry => entry.Value.ToDictionary(value => value.ProtocolId, StringComparer.Ordinal),
            StringComparer.Ordinal);

        var sameDateSource = string.Equals(
            begin.DateField.FieldId,
            end.DateField.FieldId,
            StringComparison.Ordinal);

        // All fields contain the same protocols.
        var entries = valuesByField[begin.TimeField.FieldId]
            .Select(value => CreateEntry(
                value.ProtocolId,
                value.ProtocolDate,
                begin,
                end,
                sameDateSource,
                lookup))
            .OrderBy(entry => entry.ProtocolDate)
            .ToList();

        var countedMinutes = entries
            .Where(entry => entry.Status == DurationEntryStatus.Counted)
            .Select(entry => entry.Minutes)
            .OfType<decimal>()
            .ToList();

        return new DurationStatisticResult
        {
            Metadata = metadata,
            Begin = begin,
            End = end,
            SameDateSource = sameDateSource,

            ProtocolsCounted = countedMinutes.Count,
            ProtocolsWithoutField = entries.Count(entry => entry.Status == DurationEntryStatus.FieldMissing),
            ProtocolsWithMissingValue = entries.Count(entry => entry.Status == DurationEntryStatus.ValueMissing),
            ProtocolsWithInvalidValue = entries.Count(entry => entry.Status == DurationEntryStatus.InvalidValue),
            ProtocolsWithEndBeforeBegin = entries.Count(entry => entry.Status == DurationEntryStatus.EndBeforeBegin),
            ProtocolsWithEndOnNextDay = entries.Count(entry =>
                entry.Status == DurationEntryStatus.Counted && entry.EndMovedToNextDay),

            Statistics = StatisticMath.Describe(
                countedMinutes,
                "Dauer pro Protokoll",
                unit: "min",
                includeSum: true),

            Entries = entries
        };
    }

    private static DurationProtocolEntry CreateEntry(
        string protocolId,
        DateTimeOffset protocolDate,
        DurationPointDefinition begin,
        DurationPointDefinition end,
        bool sameDateSource,
        IReadOnlyDictionary<string, Dictionary<string, ResolvedFieldValue>> lookup)
    {
        var issues = new List<DurationIssue>();

        var beginTime = ReadTime(begin, Value(lookup, begin.TimeField, protocolId), DurationPart.BeginTime, issues);
        var beginDate = ReadDate(begin.DateField, Value(lookup, begin.DateField, protocolId), DurationPart.BeginDate, issues);
        var endTime = ReadTime(end, Value(lookup, end.TimeField, protocolId), DurationPart.EndTime, issues);
        var endDate = ReadDate(end.DateField, Value(lookup, end.DateField, protocolId), DurationPart.EndDate, issues);

        DateTime? beginValue = beginDate is { } bd && beginTime is { } bt ? bd.ToDateTime(bt) : null;
        DateTime? endValue = endDate is { } ed && endTime is { } et ? ed.ToDateTime(et) : null;

        if (issues.Count > 0 || beginValue is not { } beginAt || endValue is not { } endAt)
        {
            // The most serious reason sets the status. The CSV contains all reasons.
            var status = issues.Any(issue => issue.Reason == DurationEntryStatus.FieldMissing)
                ? DurationEntryStatus.FieldMissing
                : issues.Any(issue => issue.Reason == DurationEntryStatus.InvalidValue)
                    ? DurationEntryStatus.InvalidValue
                    : DurationEntryStatus.ValueMissing;

            return new DurationProtocolEntry(
                protocolId, protocolDate, beginValue, endValue, null, false, status, issues);
        }

        var endMovedToNextDay = false;
        if (sameDateSource && endAt < beginAt)
        {
            endAt = endAt.AddDays(1);
            endMovedToNextDay = true;
        }

        var duration = LocalDateTimeParser.Duration(beginAt, endAt);
        if (duration < TimeSpan.Zero)
        {
            return new DurationProtocolEntry(
                protocolId, protocolDate, beginAt, endAt, null, false,
                DurationEntryStatus.EndBeforeBegin, []);
        }

        return new DurationProtocolEntry(
            protocolId,
            protocolDate,
            beginAt,
            endAt,
            System.Math.Round((decimal)duration.TotalMinutes, 2),
            endMovedToNextDay,
            DurationEntryStatus.Counted,
            []);
    }

    private static ResolvedFieldValue? Value(
        IReadOnlyDictionary<string, Dictionary<string, ResolvedFieldValue>> lookup,
        ResolvedFieldDefinition field,
        string protocolId)
    {
        return lookup[field.FieldId].GetValueOrDefault(protocolId);
    }

    private static TimeOnly? ReadTime(
        DurationPointDefinition point,
        ResolvedFieldValue? value,
        DurationPart part,
        List<DurationIssue> issues)
    {
        var raw = ReadRaw(point.TimeField, point.TimeStatus ?? AlarmTimeValueType, value, part, issues);
        if (raw is null)
        {
            return null;
        }

        var parsed = point.TimeField.FieldType switch
        {
            // Only a time. Older values with a date return their time.
            "Time" or StatusTimesType => LocalDateTimeParser.TryParseTime(raw, out var time) ? time : (TimeOnly?)null,
            // Date and time. A date alone is not a time.
            _ => LocalDateTimeParser.TryParseDateTime(raw, out var dateTime) ? TimeOnly.FromDateTime(dateTime) : null
        };

        if (parsed is null)
        {
            issues.Add(new DurationIssue(part, DurationEntryStatus.InvalidValue));
        }

        return parsed;
    }

    private static DateOnly? ReadDate(
        ResolvedFieldDefinition field,
        ResolvedFieldValue? value,
        DurationPart part,
        List<DurationIssue> issues)
    {
        var valueType = string.Equals(field.FieldType, StatusTimesType, StringComparison.Ordinal)
            ? StatusDateValueType
            : AlarmTimeValueType;
        var raw = ReadRaw(field, valueType, value, part, issues);
        if (raw is null)
        {
            return null;
        }

        if (LocalDateTimeParser.TryParseDate(raw, out var date))
        {
            return date;
        }

        issues.Add(new DurationIssue(part, DurationEntryStatus.InvalidValue));
        return null;
    }

    private static string? ReadRaw(
        ResolvedFieldDefinition field,
        string valueClassType,
        ResolvedFieldValue? value,
        DurationPart part,
        List<DurationIssue> issues)
    {
        if (value is null || !value.FieldExists)
        {
            issues.Add(new DurationIssue(part, DurationEntryStatus.FieldMissing));
            return null;
        }

        if (field.FieldType is StatusTimesType or AlarmAutofillType)
        {
            var entry = FindValueClass(value.Values, valueClassType);
            if (string.IsNullOrWhiteSpace(entry))
            {
                issues.Add(new DurationIssue(part, DurationEntryStatus.ValueMissing));
                return null;
            }
            return entry;
        }

        var filled = value.Values
            .Where(raw => !string.IsNullOrWhiteSpace(raw))
            .ToList();

        if (filled.Count == 0)
        {
            issues.Add(new DurationIssue(part, DurationEntryStatus.ValueMissing));
            return null;
        }

        // These fields have exactly one value. More than one is ambiguous.
        if (filled.Count > 1)
        {
            issues.Add(new DurationIssue(part, DurationEntryStatus.InvalidValue));
            return null;
        }

        return filled[0];
    }

    private static string? FindValueClass(
        IReadOnlyList<string?> values,
        string type)
    {
        foreach (var raw in values)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            ValueClass? entry;
            try
            {
                entry = JsonSerializer.Deserialize<ValueClass>(raw);
            }
            catch (JsonException)
            {
                continue;
            }

            if (entry is not null && string.Equals(entry.Type, type, StringComparison.Ordinal))
            {
                return entry.Value;
            }
        }

        return null;
    }
}
