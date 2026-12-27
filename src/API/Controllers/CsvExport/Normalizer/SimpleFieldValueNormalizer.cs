using System.Text.Json;
using API.Controllers.CsvExport.Models.Internal;
using HVO.Fields;

namespace API.Controllers.CsvExport.Normalizer;

public sealed class SimpleFieldValueNormalizer
{
    public SimpleFieldNormalizationResult Normalize(
        IReadOnlyList<ResolvedFieldValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var normalizedValues = new List<NormalizedSimpleFieldValue>();

        foreach (var value in values)
        {
            if (!value.FieldExists)
            {
                continue;
            }

            foreach (var rawValue in value.Values)
            {
                if (string.IsNullOrWhiteSpace(rawValue))
                {
                    continue;
                }

                normalizedValues.Add(
                    new NormalizedSimpleFieldValue
                    {
                        ProtocolId = value.ProtocolId,
                        Value = rawValue.Trim()
                    });
            }
        }

        return new SimpleFieldNormalizationResult
        {
            Values = normalizedValues,
            InvalidValueCount = 0
        };
    }

    // Reads yes/no fields. A missing value counts as empty, so that it is part of the distribution.
    public SimpleFieldNormalizationResult NormalizeBoolean(
        IReadOnlyList<ResolvedFieldValue> values,
        string trueLabel,
        string falseLabel,
        string emptyLabel = "Leer")
    {
        ArgumentNullException.ThrowIfNull(values);

        var normalizedValues = new List<NormalizedSimpleFieldValue>();
        var invalidValueCount = 0;

        foreach (var value in values)
        {
            if (!value.FieldExists)
            {
                continue;
            }

            var rawValue = value.Values.Count > 0
                ? value.Values[0]
                : null;

            if (string.IsNullOrWhiteSpace(rawValue))
            {
                normalizedValues.Add(
                    new NormalizedSimpleFieldValue
                    {
                        ProtocolId = value.ProtocolId,
                        Value = emptyLabel
                    });
                continue;
            }

            if (!bool.TryParse(rawValue, out var boolValue))
            {
                invalidValueCount++;
                continue;
            }

            normalizedValues.Add(
                new NormalizedSimpleFieldValue
                {
                    ProtocolId = value.ProtocolId,
                    Value = boolValue ? trueLabel : falseLabel
                });
        }

        return new SimpleFieldNormalizationResult
        {
            Values = normalizedValues,
            InvalidValueCount = invalidValueCount
        };
    }

    // Reads the entries of one option type from fields that store their values as JSON.
    public SimpleFieldNormalizationResult NormalizeValueClassByType(
        IReadOnlyList<ResolvedFieldValue> values,
        string targetType)
    {
        ArgumentNullException.ThrowIfNull(values);

        var normalizedValues = new List<NormalizedSimpleFieldValue>();
        var invalidValueCount = 0;

        foreach (var value in values)
        {
            if (!value.FieldExists)
            {
                continue;
            }

            foreach (var rawValue in value.Values)
            {
                if (string.IsNullOrWhiteSpace(rawValue))
                {
                    continue;
                }

                ValueClass? entry;

                try
                {
                    entry = JsonSerializer.Deserialize<ValueClass>(rawValue);
                }
                catch (JsonException)
                {
                    invalidValueCount++;
                    continue;
                }

                if (entry is null ||
                    !string.Equals(entry.Type, targetType, StringComparison.Ordinal))
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(entry.Value))
                {
                    continue;
                }

                normalizedValues.Add(
                    new NormalizedSimpleFieldValue
                    {
                        ProtocolId = value.ProtocolId,
                        Value = entry.Value.Trim()
                    });
            }
        }

        return new SimpleFieldNormalizationResult
        {
            Values = normalizedValues,
            InvalidValueCount = invalidValueCount
        };
    }
}
