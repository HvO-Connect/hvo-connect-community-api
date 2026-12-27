using System.Text.Json;
using API.Controllers.CsvExport.Models.Internal;
using HVO.Domain;
using HVO.Fields;

namespace API.Controllers.CsvExport.Normalizer;

// Adds up the volume of each protocol in ml. An entry without a volume is calculated from rate and duration if
// possible.
internal static class VolumeNormalizationHelper
{
    private static readonly JsonSerializerOptions JsonOptions =
        new() { PropertyNameCaseInsensitive = true };

    public static NumericFieldValueSet NormalizeTotalVolumePerProtocol(
        IReadOnlyList<ResolvedFieldValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var totalsPerProtocol = new List<decimal>();
        var protocolIds = new HashSet<string>(StringComparer.Ordinal);
        var invalidValueCount = 0;

        foreach (var value in values)
        {
            if (!value.FieldExists)
            {
                continue;
            }

            var (totalMl, hasEntry, invalidCount) = NormalizeProtocolEntries(value.Values);
            invalidValueCount += invalidCount;

            if (hasEntry)
            {
                totalsPerProtocol.Add(totalMl);
                protocolIds.Add(value.ProtocolId);
            }
        }

        return new NumericFieldValueSet
        {
            Values = totalsPerProtocol,
            ProtocolIds = protocolIds,
            InvalidValueCount = invalidValueCount
        };
    }

    private static (decimal TotalMl, bool HasEntry, int InvalidCount) NormalizeProtocolEntries(
        IReadOnlyList<string?> rawValues)
    {
        decimal totalMl = 0;
        var hasEntry = false;
        var invalidCount = 0;

        foreach (var rawValue in rawValues)
        {
            if (string.IsNullOrWhiteSpace(rawValue))
            {
                continue;
            }

            var entryMl = TryCalculateEntryMl(rawValue);

            if (entryMl is null)
            {
                invalidCount++;
                continue;
            }

            totalMl += entryMl.Value;
            hasEntry = true;
        }

        return (totalMl, hasEntry, invalidCount);
    }

    private static decimal? TryCalculateEntryMl(string rawValue)
    {
        VolumeEntry? entry;

        try
        {
            entry = JsonSerializer.Deserialize<VolumeEntry>(rawValue, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }

        if (entry is null)
        {
            return null;
        }

        if (entry.Volume is not null && !string.IsNullOrWhiteSpace(entry.VolumeUnit))
        {
            return ConvertToMl(entry.Volume.Value, entry.VolumeUnit);
        }

        return TryCalculateVolumeFromRateMl(entry);
    }

    private static decimal? TryCalculateVolumeFromRateMl(VolumeEntry entry)
    {
        if (entry.Rate is null || string.IsNullOrWhiteSpace(entry.RateUnit))
        {
            return null;
        }

        if (entry.Start is null || entry.Stop is null)
        {
            return null;
        }

        var duration = LocalDateTimeParser.Duration(entry.Start.Value, entry.Stop.Value);
        if (duration <= TimeSpan.Zero)
        {
            return null;
        }

        var hours = (decimal)duration.TotalHours;
        var minutes = (decimal)duration.TotalMinutes;

        return entry.RateUnit.Trim().ToLowerInvariant() switch
        {
            "ml/h" => entry.Rate.Value * hours,
            "ml/min" => entry.Rate.Value * minutes,
            "l/h" => entry.Rate.Value * 1000 * hours,
            "l/min" => entry.Rate.Value * 1000 * minutes,
            "µl/h" => entry.Rate.Value / 1000 * hours,
            "µl/min" => entry.Rate.Value / 1000 * minutes,
            _ => null
        };
    }

    private static decimal ConvertToMl(decimal value, string unit)
    {
        return unit.Trim().ToLowerInvariant() switch
        {
            "ml" => value,
            "l" => value * 1000,
            "µl" => value / 1000,
            _ => value
        };
    }
}
