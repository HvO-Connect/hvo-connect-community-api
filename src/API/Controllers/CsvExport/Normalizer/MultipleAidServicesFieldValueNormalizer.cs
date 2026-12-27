using System.Text.Json;
using API.Controllers.CsvExport.Models.Internal;
using HVO.Fields;

namespace API.Controllers.CsvExport.Normalizer;

// Counts the filled entries of each protocol. Protocols without entries count as 0, so that the average includes all
// protocols.
public sealed class MultipleAidServicesFieldValueNormalizer
{
    private static readonly JsonSerializerOptions JsonOptions =
        new() { PropertyNameCaseInsensitive = true };

    public NumericFieldValueSet Normalize(
        IReadOnlyList<ResolvedFieldValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var countsPerProtocol = new List<decimal>();
        var protocolIds = new HashSet<string>(StringComparer.Ordinal);
        var invalidValueCount = 0;

        foreach (var value in values)
        {
            if (!value.FieldExists)
            {
                continue;
            }

            var (count, invalidCount) = CountFilledEntries(value.Values);
            invalidValueCount += invalidCount;

            countsPerProtocol.Add(count);

            if (count > 0)
            {
                protocolIds.Add(value.ProtocolId);
            }
        }

        return new NumericFieldValueSet
        {
            Values = countsPerProtocol,
            ProtocolIds = protocolIds,
            InvalidValueCount = invalidValueCount
        };
    }

    private static (int Count, int InvalidCount) CountFilledEntries(
        IReadOnlyList<string?> rawValues)
    {
        var count = 0;
        var invalidCount = 0;

        foreach (var rawValue in rawValues)
        {
            if (string.IsNullOrWhiteSpace(rawValue))
            {
                continue;
            }

            MultipleAidEntry? entry;

            try
            {
                entry = JsonSerializer.Deserialize<MultipleAidEntry>(rawValue, JsonOptions);
            }
            catch (JsonException)
            {
                invalidCount++;
                continue;
            }

            if (entry is null)
            {
                invalidCount++;
                continue;
            }

            var isFilled =
                !string.IsNullOrWhiteSpace(entry.PatientName) ||
                !string.IsNullOrWhiteSpace(entry.Time) ||
                !string.IsNullOrWhiteSpace(entry.AidDescription);

            if (isFilled)
            {
                count++;
            }
        }

        return (count, invalidCount);
    }
}
