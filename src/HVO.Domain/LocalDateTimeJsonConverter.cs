using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HVO.Domain;

// Reads time values like LocalDateTimeParser and writes them without a time zone.
public sealed class LocalDateTimeJsonConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return ReadValue(ref reader);
    }

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(Format(value));
    }

    internal static DateTime ReadValue(ref Utf8JsonReader reader)
    {
        var raw = reader.GetString();
        if (LocalDateTimeParser.TryParseDateTimeOrDate(raw, out var dateTime))
        {
            return dateTime;
        }
        throw new JsonException($"Ungültiger Zeitwert: '{raw}'");
    }

    internal static string Format(DateTime value)
    {
        return value.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);
    }
}

public sealed class NullableLocalDateTimeJsonConverter : JsonConverter<DateTime?>
{
    public override bool HandleNull => true;

    public override DateTime? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }
        if (reader.TokenType == JsonTokenType.String && string.IsNullOrWhiteSpace(reader.GetString()))
        {
            return null;
        }
        return LocalDateTimeJsonConverter.ReadValue(ref reader);
    }

    public override void Write(Utf8JsonWriter writer, DateTime? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }
        writer.WriteStringValue(LocalDateTimeJsonConverter.Format(value.Value));
    }
}
