using System.Globalization;
using System.Text.RegularExpressions;

namespace HVO.Domain;

// Reads and shows the dates and times of protocols. The app stores local time without a time zone, and it is never
// converted.
// Old values are also supported:
// "Z" (UTC) is converted to the time zone of the customer.
// An offset ("+04:00") is ignored, because the time is already local.
// "dd.MM.yyyy HH:mm" comes from old Divera imports.
public static class LocalDateTimeParser
{
    private const string DefaultTimeZoneId = "Europe/Berlin";

    // Time zone of the customer, set with TIME_ZONE. The default is Europe/Berlin.
    public static TimeZoneInfo TimeZone { get; private set; } = TimeZoneInfo.FindSystemTimeZoneById(DefaultTimeZoneId);

    // Called once at the start. An unknown name stops the start.
    public static void ConfigureTimeZone(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            TimeZone = TimeZoneInfo.FindSystemTimeZoneById(DefaultTimeZoneId);
            return;
        }
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId.Trim(), out var zone))
        {
            throw new InvalidOperationException(
                $"TIME_ZONE '{timeZoneId}' ist keine bekannte Zeitzone (IANA-Name erwartet, z. B. 'Europe/Berlin').");
        }
        TimeZone = zone;
    }

    private static readonly Regex IsoPattern = new(
        @"^(?<date>\d{4}-\d{2}-\d{2})(?:[T ](?<time>\d{1,2}:\d{2}(?::\d{2}(?:[.,]\d{1,9})?)?)(?<zone>Z|[+-]\d{2}(?::?\d{2})?)?)?$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        TimeSpan.FromMilliseconds(100));

    private static readonly Regex GermanPattern = new(
        @"^(?<date>\d{1,2}\.\d{1,2}\.\d{4})(?:,?\s+(?<time>\d{1,2}:\d{2}(?::\d{2})?))?$",
        RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));

    private static readonly Regex TimePattern = new(
        @"^\d{1,2}:\d{2}(?::\d{2}(?:[.,]\d{1,9})?)?$",
        RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));

    private static readonly string[] IsoDateFormats = ["yyyy-MM-dd"];
    private static readonly string[] GermanDateFormats = ["d.M.yyyy"];
    private static readonly string[] TimeFormats = ["H:mm", "H:mm:ss"];

    // Date with time
    public static bool TryParseDateTime(string? value, out DateTime result)
    {
        if (TryParseParts(value, out var parsed) && parsed.HasDate && parsed.HasTime)
        {
            result = parsed.Value;
            return true;
        }
        result = default;
        return false;
    }

    // Date with or without time. Without one, it is 00:00.
    public static bool TryParseDateTimeOrDate(string? value, out DateTime result)
    {
        if (TryParseParts(value, out var parsed) && parsed.HasDate)
        {
            result = parsed.Value;
            return true;
        }
        result = default;
        return false;
    }

    // Date. A time is ignored.
    public static bool TryParseDate(string? value, out DateOnly result)
    {
        if (TryParseParts(value, out var parsed) && parsed.HasDate)
        {
            result = DateOnly.FromDateTime(parsed.Value);
            return true;
        }
        result = default;
        return false;
    }

    // Time, for example "14:32" or "14:32:00.000". A date is ignored.
    public static bool TryParseTime(string? value, out TimeOnly result)
    {
        if (TryParseParts(value, out var parsed) && parsed.HasTime)
        {
            result = TimeOnly.FromDateTime(parsed.Value);
            return true;
        }
        result = default;
        return false;
    }

    // For validation. Also accepts everything that was accepted before. With requireTime, a date alone is not enough.
    public static bool IsAcceptedValue(string? value, bool requireTime = false)
    {
        if (TryParseParts(value, out var parsed))
        {
            return !requireTime || parsed.HasTime;
        }
        return TryParseFallback(value, out _);
    }

    // Like TryParseDateTime, but also accepts everything that was accepted before.
    public static bool TryParseDateTimeLenient(string? value, out DateTime result)
    {
        if (TryParseParts(value, out var parsed) && parsed.HasDate)
        {
            result = parsed.Value;
            return true;
        }
        return TryParseFallback(value, out result);
    }

    // UTC values come from old data with "Z" and are converted. Everything else is already local.
    public static DateTime ToLocalWallClock(DateTime value)
    {
        return value.Kind == DateTimeKind.Utc
            ? InstantToLocal(value)
            : DateTime.SpecifyKind(value, DateTimeKind.Unspecified);
    }

    // Converts a time of the server (UTC) to the time zone of the customer, for example for PDFs.
    public static DateTime InstantToLocal(DateTime instant)
    {
        var utc = instant.Kind switch
        {
            DateTimeKind.Local => instant.ToUniversalTime(),
            DateTimeKind.Unspecified => DateTime.SpecifyKind(instant, DateTimeKind.Utc),
            _ => instant,
        };
        return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZone), DateTimeKind.Unspecified);
    }

    // Real time between two local times, also when the clocks change. Unclear times count as winter time.
    public static TimeSpan Duration(DateTime start, DateTime end)
    {
        return ToUtcInstant(end) - ToUtcInstant(start);
    }

    private static DateTime ToUtcInstant(DateTime localWallClock)
    {
        var wallClock = DateTime.SpecifyKind(localWallClock, DateTimeKind.Unspecified);
        // Returns winter time for unclear times.
        return DateTime.SpecifyKind(wallClock - TimeZone.GetUtcOffset(wallClock), DateTimeKind.Utc);
    }

    // For file names
    public static DateTime LocalNow() => InstantToLocal(DateTime.UtcNow);

    // Whole days in local time: from 00:00 of the first day until 00:00 of the day after the last one.
    public static (DateTime? From, DateTime? ToExclusive) ToDayRange(DateTime? from, DateTime? to)
    {
        return (
            from is null ? null : ToLocalWallClock(from.Value).Date,
            to is null ? null : ToLocalWallClock(to.Value).Date.AddDays(1));
    }

    public static string FormatDate(DateOnly value) => value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public static string FormatTime(TimeOnly value) => value.ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string FormatDateTime(DateTime value) => value.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    public static string FormatDateTimeWithSeconds(DateTime value) => value.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);

    // Values that can't be read are shown unchanged.
    public static string DisplayDate(string? value)
    {
        return TryParseDate(value, out var date) ? FormatDate(date) : value?.Trim() ?? string.Empty;
    }

    // Values that can't be read are shown unchanged.
    public static string DisplayTime(string? value)
    {
        return TryParseTime(value, out var time) ? FormatTime(time) : value?.Trim() ?? string.Empty;
    }

    // Without a time, only the date is shown. Values that can't be read are shown unchanged.
    public static string DisplayDateTime(string? value)
    {
        if (TryParseDateTime(value, out var dateTime))
        {
            return FormatDateTime(dateTime);
        }
        return DisplayDate(value);
    }

    private readonly record struct ParsedValue(DateTime Value, bool HasDate, bool HasTime);

    private static bool TryParseParts(string? value, out ParsedValue result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }
        var trimmed = value.Trim();

        var iso = IsoPattern.Match(trimmed);
        if (iso.Success)
        {
            return TryBuildIso(iso, out result);
        }

        var german = GermanPattern.Match(trimmed);
        if (german.Success)
        {
            if (!DateOnly.TryParseExact(german.Groups["date"].Value, GermanDateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                return false;
            }
            var hasTime = german.Groups["time"].Success;
            var time = TimeOnly.MinValue;
            if (hasTime && !TryParseTimePart(german.Groups["time"].Value, out time))
            {
                return false;
            }
            result = new ParsedValue(date.ToDateTime(time, DateTimeKind.Unspecified), HasDate: true, hasTime);
            return true;
        }

        if (TimePattern.IsMatch(trimmed) && TryParseTimePart(trimmed, out var timeOnly))
        {
            result = new ParsedValue(DateOnly.MinValue.ToDateTime(timeOnly, DateTimeKind.Unspecified), HasDate: false, HasTime: true);
            return true;
        }

        return false;
    }

    private static bool TryBuildIso(Match iso, out ParsedValue result)
    {
        result = default;
        if (!DateOnly.TryParseExact(iso.Groups["date"].Value, IsoDateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return false;
        }
        if (!iso.Groups["time"].Success)
        {
            result = new ParsedValue(date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), HasDate: true, HasTime: false);
            return true;
        }
        if (!TryParseTimePart(iso.Groups["time"].Value, out var time))
        {
            return false;
        }

        var value = date.ToDateTime(time, DateTimeKind.Unspecified);
        if (string.Equals(iso.Groups["zone"].Value, "Z", StringComparison.OrdinalIgnoreCase))
        {
            value = InstantToLocal(DateTime.SpecifyKind(value, DateTimeKind.Utc));
        }
        result = new ParsedValue(value, HasDate: true, HasTime: true);
        return true;
    }

    // "H:mm" or "H:mm:ss" with any number of decimals
    private static bool TryParseTimePart(string value, out TimeOnly result)
    {
        var separator = value.IndexOfAny(['.', ',']);
        var main = separator >= 0 ? value[..separator] : value;
        if (!TimeOnly.TryParseExact(main, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
        {
            return false;
        }
        if (separator >= 0)
        {
            var fraction = value[(separator + 1)..];
            var digits = fraction.Length > 7 ? fraction[..7] : fraction.PadRight(7, '0');
            result = result.Add(TimeSpan.FromTicks(long.Parse(digits, CultureInfo.InvariantCulture)));
        }
        return true;
    }

    // The old way of reading values
    private static bool TryParseFallback(string? value, out DateTime result)
    {
        if (!string.IsNullOrWhiteSpace(value)
            && DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out result)
            && result != DateTime.MinValue)
        {
            return true;
        }
        result = default;
        return false;
    }
}
