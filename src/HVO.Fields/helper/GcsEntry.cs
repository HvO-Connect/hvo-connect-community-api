using System.Text.Json.Serialization;
using HVO.Domain;

namespace HVO.Fields;

// A complete Glasgow Coma Scale at one time
public class GcsEntry
{
    // "C" = eyes closed by swelling or bandage, "T" = intubated. Both can't be assessed.
    public const string EyeNotAssessable = "C";
    public const string VerbalNotAssessable = "T";

    [JsonConverter(typeof(LocalDateTimeJsonConverter))]
    public DateTime Timestamp { get; set; }

    public string Eye { get; set; } = string.Empty;
    public string Verbal { get; set; } = string.Empty;
    public string Motor { get; set; } = string.Empty;

    public bool IsEyeNotAssessable() =>
        string.Equals(Eye.Trim(), EyeNotAssessable, StringComparison.OrdinalIgnoreCase);

    public bool IsVerbalNotAssessable() =>
        string.Equals(Verbal.Trim(), VerbalNotAssessable, StringComparison.OrdinalIgnoreCase);

    // "C" and "T" count as 0.
    public int ScoredSum() => ParseScore(Eye) + ParseScore(Verbal) + ParseScore(Motor);

    // For example "15", "8T", "7C" or "5CT"
    public string FormatTotal() =>
        $"{ScoredSum()}{(IsEyeNotAssessable() ? EyeNotAssessable : "")}{(IsVerbalNotAssessable() ? VerbalNotAssessable : "")}";

    private static int ParseScore(string value) =>
        int.TryParse(value.Trim(), out var score) ? score : 0;
}
