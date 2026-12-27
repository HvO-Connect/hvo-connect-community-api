using System.Globalization;
using System.Text.Json;
using API.Controllers.CsvExport.Models.Internal;

namespace API.Controllers.CsvExport.Normalizer;

// Reads the values of Measurement and MeasurementTimeSeries fields. Both store the type and the value as JSON.
public sealed class MeasurementFieldValueNormalizer
{
    // Only blood sugar has special values (LO/LOW, HI/HIGH).
    private const string SpecialValueParameterType = "BZ";

    private static readonly HashSet<string> LowMarkers =
        new(StringComparer.OrdinalIgnoreCase) { "LO", "LOW" };

    private static readonly HashSet<string> HighMarkers =
        new(StringComparer.OrdinalIgnoreCase) { "HI", "HIGH" };

    // Blood pressure is stored as "sys/dia", or as one number if only the systolic value was measured.
    private static readonly HashSet<string> BloodPressureParameterTypes =
        new(StringComparer.Ordinal) { "NIBP", "IBP" };

    public MeasurementNormalizationResult Normalize(
        IReadOnlyList<ResolvedFieldValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var normalizedValues = new List<NormalizedMeasurementValue>();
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

                if (!TryExtractEntry(rawValue, out var type, out var rawEntryValue, out var displayName))
                {
                    invalidValueCount++;
                    continue;
                }

                if (string.IsNullOrWhiteSpace(rawEntryValue))
                {
                    continue;
                }

                if (!TryNormalizeEntry(value.ProtocolId, type, rawEntryValue.Trim(), displayName, normalizedValues))
                {
                    invalidValueCount++;
                }
            }
        }

        return new MeasurementNormalizationResult
        {
            Values = normalizedValues,
            InvalidValueCount = invalidValueCount
        };
    }

    private static bool TryExtractEntry(
        string rawValue,
        out string type,
        out string? rawEntryValue,
        out string? displayName)
    {
        type = string.Empty;
        rawEntryValue = null;
        displayName = null;

        try
        {
            using var document = JsonDocument.Parse(rawValue);
            var root = document.RootElement;

            if (!TryGetPropertyIgnoreCase(root, "Type", out var typeElement))
            {
                return false;
            }

            type = typeElement.GetString() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(type))
            {
                return false;
            }

            if (TryGetPropertyIgnoreCase(root, "Value", out var valueElement))
            {
                rawEntryValue = valueElement.GetString();
            }

            if (TryGetPropertyIgnoreCase(root, "Name", out var nameElement))
            {
                displayName = nameElement.GetString();
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryGetPropertyIgnoreCase(
        JsonElement element,
        string propertyName,
        out JsonElement value)
    {
        if (element.TryGetProperty(propertyName, out value))
        {
            return true;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        return false;
    }

    private static bool TryNormalizeEntry(
        string protocolId,
        string type,
        string rawValue,
        string? displayName,
        List<NormalizedMeasurementValue> normalizedValues)
    {
        if (BloodPressureParameterTypes.Contains(type))
        {
            return TryNormalizeBloodPressure(protocolId, type, rawValue, displayName, normalizedValues);
        }

        if (string.Equals(type, SpecialValueParameterType, StringComparison.Ordinal))
        {
            if (LowMarkers.Contains(rawValue))
            {
                normalizedValues.Add(
                    new NormalizedMeasurementValue
                    {
                        ProtocolId = protocolId,
                        ParameterType = type,
                        DisplayName = displayName,
                        IsLowMarker = true
                    });
                return true;
            }

            if (HighMarkers.Contains(rawValue))
            {
                normalizedValues.Add(
                    new NormalizedMeasurementValue
                    {
                        ProtocolId = protocolId,
                        ParameterType = type,
                        DisplayName = displayName,
                        IsHighMarker = true
                    });
                return true;
            }
        }

        var numericValue = TryParseDecimal(rawValue);

        if (numericValue is null)
        {
            return false;
        }

        normalizedValues.Add(
            new NormalizedMeasurementValue
            {
                ProtocolId = protocolId,
                ParameterType = type,
                DisplayName = displayName,
                NumericValue = numericValue
            });

        return true;
    }

    // Reads "sys/dia" or one number. One number counts as the systolic value.
    private static bool TryNormalizeBloodPressure(
        string protocolId,
        string type,
        string rawValue,
        string? displayName,
        List<NormalizedMeasurementValue> normalizedValues)
    {
        var parts = rawValue.Contains('/', StringComparison.Ordinal)
            ? rawValue.Split('/', 2)
            : [rawValue];

        var systolic = TryParseDecimal(parts[0]);
        var diastolic = parts.Length > 1
            ? TryParseDecimal(parts[1])
            : null;

        var addedAny = false;

        if (systolic is not null)
        {
            normalizedValues.Add(
                new NormalizedMeasurementValue
                {
                    ProtocolId = protocolId,
                    ParameterType = $"{type} (systolisch)",
                    DisplayName = displayName is null ? null : $"{displayName} (systolisch)",
                    NumericValue = systolic
                });
            addedAny = true;
        }

        if (diastolic is not null)
        {
            normalizedValues.Add(
                new NormalizedMeasurementValue
                {
                    ProtocolId = protocolId,
                    ParameterType = $"{type} (diastolisch)",
                    DisplayName = displayName is null ? null : $"{displayName} (diastolisch)",
                    NumericValue = diastolic
                });
            addedAny = true;
        }

        return addedAny;
    }

    private static decimal? TryParseDecimal(string value)
    {
        var normalized = value.Trim().Replace(',', '.');

        return decimal.TryParse(
            normalized,
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out var result)
                ? result
                : null;
    }
}
