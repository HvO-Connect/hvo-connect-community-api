using System.Text.Json;
using API.Controllers.CsvExport.Models.Internal;

namespace API.Controllers.CsvExport.Normalizer;

public sealed class InjuryMapFieldValueNormalizer
{
    public InjuryMapNormalizationResult Normalize(
        IReadOnlyList<ResolvedFieldValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var labels = new List<NormalizedSimpleFieldValue>();
        var markerCountsPerProtocol = new List<decimal>();
        var protocolIds = new HashSet<string>(StringComparer.Ordinal);
        var invalidValueCount = 0;

        foreach (var value in values)
        {
            if (!value.FieldExists)
            {
                continue;
            }

            var markerCount = NormalizeProtocolEntries(value, labels, ref invalidValueCount);

            // Protocols without an injury count as 0, so that the average includes all protocols.
            markerCountsPerProtocol.Add(markerCount);

            if (markerCount > 0)
            {
                protocolIds.Add(value.ProtocolId);
            }
        }

        return new InjuryMapNormalizationResult
        {
            Labels = labels,
            MarkerCountsPerProtocol = markerCountsPerProtocol,
            ProtocolIds = protocolIds,
            InvalidValueCount = invalidValueCount
        };
    }

    private static int NormalizeProtocolEntries(
        ResolvedFieldValue value,
        List<NormalizedSimpleFieldValue> labels,
        ref int invalidValueCount)
    {
        var markerCount = 0;

        foreach (var rawValue in value.Values)
        {
            if (string.IsNullOrWhiteSpace(rawValue))
            {
                continue;
            }

            if (!TryExtractLabel(rawValue, out var label))
            {
                invalidValueCount++;
                continue;
            }

            markerCount++;

            if (!string.IsNullOrWhiteSpace(label))
            {
                labels.Add(
                    new NormalizedSimpleFieldValue
                    {
                        ProtocolId = value.ProtocolId,
                        Value = label.Trim()
                    });
            }
        }

        return markerCount;
    }

    private static bool TryExtractLabel(string rawValue, out string? label)
    {
        label = null;

        try
        {
            using var document = JsonDocument.Parse(rawValue);

            label = document.RootElement.TryGetProperty("text", out var textElement)
                ? textElement.GetString()
                : null;

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
