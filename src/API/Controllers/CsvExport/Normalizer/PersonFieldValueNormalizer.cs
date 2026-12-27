using System.Text.Json;
using API.Controllers.CsvExport.Models.Internal;
using HVO.Domain;
using HVO.Fields;

namespace API.Controllers.CsvExport.Normalizer;

// Reads the age at the date of the protocol from the birthday. Other personal data is not used.
public sealed class PersonFieldValueNormalizer
{
    private enum BirthdayLookupStatus
    {
        NotApplicable,
        Invalid,
        Found
    }

    public NumericFieldValueSet NormalizeAge(
        IReadOnlyList<ResolvedFieldValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var ages = new List<decimal>();
        var protocolIds = new HashSet<string>(StringComparer.Ordinal);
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

                var status = TryExtractBirthdayAge(rawValue, value.ProtocolDate.Date, out var age);

                if (status == BirthdayLookupStatus.NotApplicable)
                {
                    continue;
                }

                if (status == BirthdayLookupStatus.Invalid)
                {
                    invalidValueCount++;
                    continue;
                }

                ages.Add(age);
                protocolIds.Add(value.ProtocolId);
            }
        }

        return new NumericFieldValueSet
        {
            Values = ages,
            ProtocolIds = protocolIds,
            InvalidValueCount = invalidValueCount
        };
    }

    private static BirthdayLookupStatus TryExtractBirthdayAge(
        string rawValue,
        DateTime referenceDate,
        out int age)
    {
        age = 0;

        ValueClass? entry;

        try
        {
            entry = JsonSerializer.Deserialize<ValueClass>(rawValue);
        }
        catch (JsonException)
        {
            return BirthdayLookupStatus.Invalid;
        }

        if (entry is null ||
            !string.Equals(entry.Type, "Birthday", StringComparison.Ordinal))
        {
            return BirthdayLookupStatus.NotApplicable;
        }

        if (string.IsNullOrWhiteSpace(entry.Value))
        {
            return BirthdayLookupStatus.NotApplicable;
        }

        if (!TryParseBirthday(entry.Value, out var birthday))
        {
            return BirthdayLookupStatus.Invalid;
        }

        age = CalculateAge(birthday, referenceDate);

        return age < 0
            ? BirthdayLookupStatus.Invalid
            : BirthdayLookupStatus.Found;
    }

    // Reads "d.M.yyyy" and ISO 8601. DateTime.TryParse is not used, because it could swap day and month.
    private static bool TryParseBirthday(string rawValue, out DateTime birthday)
    {
        if (LocalDateTimeParser.TryParseDate(rawValue, out var date))
        {
            birthday = date.ToDateTime(TimeOnly.MinValue);
            return true;
        }
        birthday = default;
        return false;
    }

    private static int CalculateAge(DateTime birthday, DateTime referenceDate)
    {
        var age = referenceDate.Year - birthday.Year;

        if (birthday.Date > referenceDate.AddYears(-age))
        {
            age--;
        }

        return age;
    }
}
