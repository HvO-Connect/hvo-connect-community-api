using System.Globalization;
using System.Text.RegularExpressions;
using API.Controllers.CsvExport.Math;
using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Models.Results;
using API.Controllers.CsvExport.Resolver;

namespace API.Controllers.CsvExport.Evaluator;

// Adds up numbers of a text field, for example working hours. Entries that are not a number are not counted, but
// listed in the CSV.
public sealed partial class FieldSumStatisticEvaluator
{
    private static readonly IReadOnlySet<string> SupportedFieldTypes =
        new HashSet<string>(StringComparer.Ordinal) { "Text", "SmallText" };

    private readonly FieldResolver _fieldResolver;
    private readonly FieldValueResolver _fieldValueResolver;

    public FieldSumStatisticEvaluator(
        FieldResolver fieldResolver,
        FieldValueResolver fieldValueResolver)
    {
        _fieldResolver = fieldResolver;
        _fieldValueResolver = fieldValueResolver;
    }

    public async Task<FieldSumStatisticResult> EvaluateAsync(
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

    // Internal, so that the tests can use it.
    internal static FieldSumStatisticResult Evaluate(
        ResolvedFieldDefinition field,
        IReadOnlyList<ResolvedFieldValue> values,
        StatisticResultMetadata metadata)
    {
        if (!SupportedFieldTypes.Contains(field.FieldType))
        {
            // The controller returns 400 for an ArgumentException, because the wrong field was selected.
            throw new ArgumentException(
                $"Die Summenstatistik ist nur für Textfelder möglich, " +
                $"das Feld '{field.DisplayName}' hat den Typ '{field.FieldType}'.",
                nameof(field));
        }

        var entries = values
            .Select(CreateEntry)
            .OrderBy(entry => entry.ProtocolDate)
            .ToList();

        var countedValues = entries
            .Select(entry => entry.NumericValue)
            .OfType<decimal>()
            .ToList();

        return new FieldSumStatisticResult
        {
            Metadata = metadata,

            FieldId = field.FieldId,
            FieldName = field.DisplayName,
            FieldType = field.FieldType,

            ProtocolsWithField = entries.Count(entry => entry.Status != FieldSumEntryStatus.FieldMissing),
            ProtocolsWithoutField = entries.Count(entry => entry.Status == FieldSumEntryStatus.FieldMissing),
            ProtocolsWithNumber = entries.Count(entry => entry.Status == FieldSumEntryStatus.Counted),
            ProtocolsWithoutValue = entries.Count(entry => entry.Status == FieldSumEntryStatus.Empty),
            ProtocolsWithInvalidValue = entries.Count(entry => entry.Status == FieldSumEntryStatus.NotANumber),

            Statistics = StatisticMath.Describe(
                countedValues,
                "Eingetragener Zahlenwert pro Protokoll",
                includeSum: true),

            Entries = entries
        };
    }

    private static FieldSumProtocolEntry CreateEntry(
        ResolvedFieldValue value)
    {
        if (!value.FieldExists)
        {
            return new FieldSumProtocolEntry(
                value.ProtocolId,
                value.ProtocolDate,
                string.Empty,
                null,
                FieldSumEntryStatus.FieldMissing);
        }

        var filledValues = value.Values
            .OfType<string>()
            .Where(raw => !string.IsNullOrWhiteSpace(raw))
            .Select(raw => raw.Trim())
            .ToList();

        if (filledValues.Count == 0)
        {
            return new FieldSumProtocolEntry(
                value.ProtocolId,
                value.ProtocolDate,
                string.Empty,
                null,
                FieldSumEntryStatus.Empty);
        }

        // A text field has exactly one value. More than one is ambiguous and is not counted.
        var rawValue = string.Join(" | ", filledValues);

        if (filledValues.Count > 1 || !TryParseNumber(filledValues[0], out var number))
        {
            return new FieldSumProtocolEntry(
                value.ProtocolId,
                value.ProtocolDate,
                rawValue,
                null,
                FieldSumEntryStatus.NotANumber);
        }

        return new FieldSumProtocolEntry(
            value.ProtocolId,
            value.ProtocolDate,
            rawValue,
            number,
            FieldSumEntryStatus.Counted);
    }

    // Accepts only digits with at most one decimal separator ("7", "7,5", "7.5"). Signs, units and thousands
    // separators are not accepted, because "1.234" could have two meanings.
    internal static bool TryParseNumber(string? raw, out decimal number)
    {
        number = 0m;

        if (raw is null)
        {
            return false;
        }

        var trimmed = raw.Trim();

        if (!NumberPattern().IsMatch(trimmed))
        {
            return false;
        }

        // Returns false if the number is too large.
        return decimal.TryParse(
            trimmed.Replace(',', '.'),
            NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out number);
    }

    // [0-9] instead of \d, because \d also matches digits of other scripts.
    [GeneratedRegex(@"^[0-9]+(?:[.,][0-9]+)?$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NumberPattern();
}
