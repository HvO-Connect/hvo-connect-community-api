using System.Text.Json.Serialization;
using HVO.Domain;

namespace HVO.Fields;

public class MeasurementTimeSeriesEntry
{
    [JsonConverter(typeof(LocalDateTimeJsonConverter))]
    public DateTime Timestamp { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}
