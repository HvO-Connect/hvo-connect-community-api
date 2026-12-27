using System.Text.Json;
using System.Text.Json.Serialization;

namespace HVO.Fields;

public class PerfusorEntry
{
    public string? Drug { get; set; }
    public double? Rate { get; set; }
    public string? RateUnit { get; set; }
    public double? Concentration { get; set; }
    public string? ConcentrationUnit { get; set; }
    public double? Volume { get; set; }
    public DateTime? Start { get; set; }
    public DateTime? Stop { get; set; }
    public bool? Bolus { get; set; }
    
}
