using API.Controllers.CsvExport.Math;
using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Models.Results;
using API.Controllers.CsvExport.Normalizer;
using API.Controllers.CsvExport.Resolver;
using HVO.Domain.Data;

namespace API.Controllers.CsvExport.Evaluator;

public sealed class FieldAnalysisStatisticEvaluator
{
    private readonly FieldResolver _fieldResolver;
    private readonly FieldValueResolver _fieldValueResolver;

    private readonly SimpleFieldValueNormalizer _simpleNormalizer;
    private readonly MeasurementFieldValueNormalizer _measurementNormalizer;
    private readonly PersonFieldValueNormalizer _personNormalizer;
    private readonly InjuryMapFieldValueNormalizer _injuryMapNormalizer;
    private readonly VolumeInFieldValueNormalizer _volumeInNormalizer;
    private readonly VolumeOutFieldValueNormalizer _volumeOutNormalizer;
    private readonly MultipleAidServicesFieldValueNormalizer _multipleAidServicesNormalizer;

    public FieldAnalysisStatisticEvaluator(
        FieldResolver fieldResolver,
        FieldValueResolver fieldValueResolver,
        SimpleFieldValueNormalizer simpleNormalizer,
        MeasurementFieldValueNormalizer measurementNormalizer,
        PersonFieldValueNormalizer personNormalizer,
        InjuryMapFieldValueNormalizer injuryMapNormalizer,
        VolumeInFieldValueNormalizer volumeInNormalizer,
        VolumeOutFieldValueNormalizer volumeOutNormalizer,
        MultipleAidServicesFieldValueNormalizer multipleAidServicesNormalizer)
    {
        _fieldResolver = fieldResolver;
        _fieldValueResolver = fieldValueResolver;
        _simpleNormalizer = simpleNormalizer;
        _measurementNormalizer = measurementNormalizer;
        _personNormalizer = personNormalizer;
        _injuryMapNormalizer = injuryMapNormalizer;
        _volumeInNormalizer = volumeInNormalizer;
        _volumeOutNormalizer = volumeOutNormalizer;
        _multipleAidServicesNormalizer = multipleAidServicesNormalizer;
    }

    public async Task<FieldAnalysisStatisticResult> EvaluateAsync(
        ProtocolGroupBucket bucket,
        string fieldId,
        StatisticResultMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bucket);
        ArgumentNullException.ThrowIfNull(metadata);

        if (string.IsNullOrWhiteSpace(fieldId))
        {
            throw new ArgumentException(
                "Die Feld-ID darf nicht leer sein.",
                nameof(fieldId));
        }

        var fieldDefinition = await _fieldResolver.ResolveAsync(
            bucket,
            fieldId,
            cancellationToken).ConfigureAwait(false);

        var resolvedValues = _fieldValueResolver.Resolve(
            bucket,
            fieldDefinition);

        var protocolsWithField = resolvedValues.Count(x => x.FieldExists);
        var protocolsWithoutField = resolvedValues.Count(x => !x.FieldExists);

        var evaluation = EvaluateField(
            fieldDefinition,
            resolvedValues);

        return new FieldAnalysisStatisticResult
        {
            Metadata = metadata,

            FieldId = fieldDefinition.FieldId,
            FieldName = fieldDefinition.DisplayName,
            FieldType = fieldDefinition.FieldType,

            ProtocolsWithField = protocolsWithField,
            ProtocolsWithoutField = protocolsWithoutField,

            ProtocolsWithValue = evaluation.ProtocolIdsWithValue.Count,
            ProtocolsWithoutValue = protocolsWithField - evaluation.ProtocolIdsWithValue.Count,
            EvaluatedValueCount = evaluation.EvaluatedValueCount,
            InvalidValueCount = evaluation.InvalidValueCount,

            Analysis = evaluation.Analysis
        };
    }

    // Internal, so that the tests can use it.
    internal FieldAnalysisEvaluation EvaluateField(
        ResolvedFieldDefinition field,
        IReadOnlyList<ResolvedFieldValue> values)
    {
        return field.FieldType switch
        {
            "YesNo" => EvaluateSimple(
                _simpleNormalizer.NormalizeBoolean(values, "Ja", "Nein"),
                emptyValueLabel: "Leer"),

            "Checkbox" => EvaluateSimple(
                _simpleNormalizer.NormalizeBoolean(values, "Aktiviert", "Nicht aktiviert"),
                emptyValueLabel: "Leer"),

            "MultipleCheckbox" or
            "Singleselect" or
            "Multiselect" or
            "SingleUser" or
            "MultipleUser"
                => EvaluateSimple(_simpleNormalizer.Normalize(values)),

            "AlarmAutofill" => EvaluateAlarmAutofill(values),

            "Measurement" or "MeasurementTimeSeries" => EvaluateMeasurement(values),

            "Personaldata" => EvaluatePersonalData(values),

            "InjuryMap" => EvaluateInjuryMap(values),

            "VolumeIn" => EvaluateVolume(
                _volumeInNormalizer.Normalize(values),
                "Verabreichte Menge pro Protokoll"),

            "VolumeOut" => EvaluateVolume(
                _volumeOutNormalizer.Normalize(values),
                "Ausgeschiedene/verlorene Menge pro Protokoll"),

            "MultipleAidServices" => EvaluateMultipleAidServices(values),

            "Text" or
            "SmallText" or
            "ProcessNumber" or
            "Date" or
            "Time" or
            "Timestamp" or
            "DateTime"
                => throw new NotSupportedException(
                    $"Für den Feldtyp '{field.FieldType}' werden keine Statistiken angeboten."),

            "Odometer" => throw new NotSupportedException(
                "Für Kilometerstände existiert ein eigener Statistik-Export."),

            _ => throw new NotSupportedException(
                $"Der Feldtyp '{field.FieldType}' wird derzeit noch nicht unterstützt.")
        };
    }

    private static FieldAnalysisEvaluation EvaluateSimple(
        SimpleFieldNormalizationResult normalizedValues,
        string? emptyValueLabel = null)
    {
        var valueGroups = normalizedValues.Values
            .GroupBy(
                value => value.Value,
                StringComparer.Ordinal)
            .Select(group => new
            {
                Value = group.Key,
                Count = group.Count()
            })
            .OrderByDescending(group => group.Count)
            .ThenBy(group => group.Value, StringComparer.Ordinal)
            .ToList();

        // The empty value is part of the distribution, but does not count as an evaluated value.
        var countableValues = emptyValueLabel is null
            ? normalizedValues.Values
            : normalizedValues.Values
                .Where(value => !string.Equals(value.Value, emptyValueLabel, StringComparison.Ordinal))
                .ToList();

        var evaluatedValueCount = countableValues.Count;
        var protocolIdsWithValue = countableValues
            .Select(value => value.ProtocolId)
            .ToHashSet(StringComparer.Ordinal);

        var distributionTotal = normalizedValues.Values.Count;

        var distribution = valueGroups
            .Select(group => new FieldValueDistributionItem(
                group.Value,
                group.Count,
                StatisticMath.Percentage(group.Count, distributionTotal)))
            .ToList();

        return new FieldAnalysisEvaluation
        {
            Analysis = new DistributionFieldAnalysisData(
                distribution,
                valueGroups.FirstOrDefault()?.Value,
                valueGroups.FirstOrDefault()?.Count ?? 0),
            ProtocolIdsWithValue = protocolIdsWithValue,
            EvaluatedValueCount = evaluatedValueCount,
            InvalidValueCount = normalizedValues.InvalidValueCount
        };
    }

    // Only the message text of the field is evaluated.
    private FieldAnalysisEvaluation EvaluateAlarmAutofill(
        IReadOnlyList<ResolvedFieldValue> values)
    {
        return EvaluateSimple(
            _simpleNormalizer.NormalizeValueClassByType(values, "Meldetext"));
    }

    private FieldAnalysisEvaluation EvaluateMeasurement(
        IReadOnlyList<ResolvedFieldValue> values)
    {
        var normalized = _measurementNormalizer.Normalize(values);

        var parameterGroups = normalized.Values
            .GroupBy(entry => entry.ParameterType, StringComparer.Ordinal)
            .OrderBy(group => GetBaseParameterType(group.Key), StringComparer.Ordinal)
            .ThenBy(group => GetBloodPressureSortOrder(group.Key))
            .ToList();

        var measurementItems = new List<MeasurementAnalysisItem>();
        var protocolIdsWithValue = new HashSet<string>(StringComparer.Ordinal);

        foreach (var group in parameterGroups)
        {
            var numericValues = new List<decimal>();

            foreach (var entry in group)
            {
                if (entry.NumericValue is decimal numericValue)
                {
                    numericValues.Add(numericValue);
                }
            }

            var displayName = group
                .Select(entry => entry.DisplayName)
                .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name))
                ?? group.Key;

            measurementItems.Add(new MeasurementAnalysisItem(
                group.Key,
                displayName,
                StatisticMath.Describe(numericValues, "Messwerte", ResolveUnit(group.Key)),
                group.Count(entry => entry.IsLowMarker),
                group.Count(entry => entry.IsHighMarker)));

            foreach (var entry in group)
            {
                protocolIdsWithValue.Add(entry.ProtocolId);
            }
        }

        return new FieldAnalysisEvaluation
        {
            Analysis = new MeasurementFieldAnalysisData(measurementItems),
            ProtocolIdsWithValue = protocolIdsWithValue,
            EvaluatedValueCount = normalized.Values.Count,
            InvalidValueCount = normalized.InvalidValueCount
        };
    }

    private static string? ResolveUnit(string parameterType)
    {
        var baseType = GetBaseParameterType(parameterType);

        return Regexes.GetRegexes()
            .FirstOrDefault(regex => string.Equals(regex.Name, baseType, StringComparison.OrdinalIgnoreCase))
            ?.Unit;
    }

    private static string GetBaseParameterType(string parameterType)
    {
        return parameterType
            .Replace(" (systolisch)", string.Empty, StringComparison.Ordinal)
            .Replace(" (diastolisch)", string.Empty, StringComparison.Ordinal);
    }

    // Systolic values come before diastolic values in the CSV.
    private static int GetBloodPressureSortOrder(string parameterType)
    {
        if (parameterType.EndsWith(" (systolisch)", StringComparison.Ordinal))
        {
            return 0;
        }

        if (parameterType.EndsWith(" (diastolisch)", StringComparison.Ordinal))
        {
            return 1;
        }

        return 0;
    }

    private FieldAnalysisEvaluation EvaluatePersonalData(
        IReadOnlyList<ResolvedFieldValue> values)
    {
        var ageSet = _personNormalizer.NormalizeAge(values);

        return new FieldAnalysisEvaluation
        {
            Analysis = new PersonalDataFieldAnalysisData(
                StatisticMath.Describe(
                    ageSet.Values,
                    "Alter je Protokoll mit gültigem Geburtsdatum",
                    "Jahre"),
                Gender: null),
            ProtocolIdsWithValue = ageSet.ProtocolIds,
            EvaluatedValueCount = ageSet.Values.Count,
            InvalidValueCount = ageSet.InvalidValueCount
        };
    }

    private FieldAnalysisEvaluation EvaluateInjuryMap(
        IReadOnlyList<ResolvedFieldValue> values)
    {
        var normalized = _injuryMapNormalizer.Normalize(values);

        var labelEvaluation = EvaluateSimple(
            new SimpleFieldNormalizationResult
            {
                Values = normalized.Labels,
                InvalidValueCount = 0
            });

        var items = new List<CompositeFieldAnalysisItem>
        {
            new("Labels", "Verletzungsbezeichnungen", labelEvaluation.Analysis),
            new(
                "MarkerCount",
                "Verletzungsmarkierungen je Protokoll",
                StatisticMath.Describe(
                    normalized.MarkerCountsPerProtocol,
                    "Verletzungsmarkierungen pro Protokoll"))
        };

        return new FieldAnalysisEvaluation
        {
            Analysis = new CompositeFieldAnalysisData(items),
            ProtocolIdsWithValue = normalized.ProtocolIds,
            EvaluatedValueCount = normalized.Labels.Count,
            InvalidValueCount = normalized.InvalidValueCount
        };
    }

    private static FieldAnalysisEvaluation EvaluateVolume(
        NumericFieldValueSet volumeSet,
        string subject)
    {
        return new FieldAnalysisEvaluation
        {
            Analysis = StatisticMath.Describe(volumeSet.Values, subject, "ml", includeSum: true),
            ProtocolIdsWithValue = volumeSet.ProtocolIds,
            EvaluatedValueCount = volumeSet.Values.Count,
            InvalidValueCount = volumeSet.InvalidValueCount
        };
    }

    private FieldAnalysisEvaluation EvaluateMultipleAidServices(
        IReadOnlyList<ResolvedFieldValue> values)
    {
        var normalized = _multipleAidServicesNormalizer.Normalize(values);

        return new FieldAnalysisEvaluation
        {
            Analysis = StatisticMath.Describe(
                normalized.Values,
                "Hilfeleistungen pro Protokoll",
                includeSum: true),
            ProtocolIdsWithValue = normalized.ProtocolIds,
            EvaluatedValueCount = normalized.Values.Count,
            InvalidValueCount = normalized.InvalidValueCount
        };
    }
}
