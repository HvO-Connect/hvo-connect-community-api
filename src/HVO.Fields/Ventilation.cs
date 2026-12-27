using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using HVO.Domain;
using HVO.Domain.Data;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

// Settings of the ventilation over time, one entry per time: {"timestamp", "mode", "<parameter>": "<value>"}.
// The template defines the modes and their parameters. Units and limits are fixed.
public class Ventilation(Element element, FilledElements? filledElement, bool? draft)
    : Fields(element, filledElement, draft)
{
    public override string Type => "Ventilation";
    public override bool PreferFullWidth => true;

    private const string TimestampKey = "timestamp";
    private const string ModeKey = "mode";

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly Dictionary<string, RegexNameString> ParameterRegexes =
        VentilationParameters.All.ToDictionary(
            p => p.Key,
            p => Regexes.GetRegexes().Single(r => r.Name == p.RegexName),
            StringComparer.Ordinal);

    private sealed record VentilationEntry(DateTime Timestamp, string Mode, IReadOnlyDictionary<string, string> Values);

    public override bool ValidateTemplate()
    {
        try
        {
            return !element.Name.IsNullOrWhiteSpace() && TryParseModes(out _);
        }
        catch { return false; }
    }

    public override bool ValidateFilledElements()
    {
        try
        {
            if (filledElement is null)
                return false;

            if (filledElement.Value.All(v => v.IsNullOrWhiteSpace()))
                return !CheckMandeatory();

            if (!TryParseModes(out var modes))
                return false;

            foreach (var raw in filledElement.Value.Where(v => !v.IsNullOrWhiteSpace()))
            {
                if (!TryParseEntry(raw!, out var entry) || !IsValidEntry(entry, modes))
                    return false;
            }

            return true;
        }
        catch { return false; }
    }

    // Parameters of each mode
    private bool TryParseModes(out Dictionary<string, HashSet<string>> modes)
    {
        modes = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        if (element.Options is not { Count: > 0 })
            return false;

        foreach (var raw in element.Options)
        {
            if (raw.IsNullOrWhiteSpace())
                return false;

            var option = JsonSerializer.Deserialize<VentilationModeOption>(raw, JsonOptions);
            if (option is null
                || !string.Equals(option.Type?.Trim(), VentilationModeOption.ModeType, StringComparison.OrdinalIgnoreCase)
                || option.Name.IsNullOrWhiteSpace()
                || option.Parameters is not { Count: > 0 })
                return false;

            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var key in option.Parameters)
            {
                var parameter = VentilationParameters.Find(key);
                if (parameter is null || !keys.Add(parameter.Key))
                    return false;
            }

            // Either Pinsp or the pressure above PEEP, never both.
            if (keys.Contains(VentilationParameters.Pinsp) && keys.Contains(VentilationParameters.DeltaPinsp))
                return false;

            if (!modes.TryAdd(option.Name!.Trim(), keys))
                return false;
        }

        return true;
    }

    private static bool TryParseEntry(string raw, out VentilationEntry entry)
    {
        entry = null!;

        using var doc = JsonDocument.Parse(raw);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            return false;

        DateTime? timestamp = null;
        string? mode = null;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var property in doc.RootElement.EnumerateObject())
        {
            if (string.Equals(property.Name, TimestampKey, StringComparison.OrdinalIgnoreCase))
            {
                if (property.Value.ValueKind != JsonValueKind.String || !LocalDateTimeParser.TryParseDateTimeOrDate(property.Value.GetString(), out var ts))
                    return false;
                timestamp = ts;
                continue;
            }

            if (string.Equals(property.Name, ModeKey, StringComparison.OrdinalIgnoreCase))
            {
                if (property.Value.ValueKind != JsonValueKind.String)
                    return false;
                mode = property.Value.GetString()!.Trim();
                continue;
            }

            var parameter = VentilationParameters.Find(property.Name);
            if (parameter is null)
                return false;

            // Null and "" mean that nothing was entered.
            if (property.Value.ValueKind == JsonValueKind.Null)
                continue;

            // Numbers are sent as strings.
            if (property.Value.ValueKind != JsonValueKind.String)
                return false;

            var value = property.Value.GetString()!.Trim();
            if (value.Length > 0)
                values[parameter.Key] = value;
        }

        if (timestamp is null || timestamp.Value == default || string.IsNullOrEmpty(mode))
            return false;

        entry = new VentilationEntry(timestamp.Value, mode, values);
        return true;
    }

    private static bool IsValidEntry(VentilationEntry entry, Dictionary<string, HashSet<string>> modes)
    {
        if (!modes.TryGetValue(entry.Mode, out var allowedKeys))
            return false;

        foreach (var (key, value) in entry.Values)
        {
            if (!allowedKeys.Contains(key))
                return false;

            if (!Regex.IsMatch(value, ParameterRegexes[key].Regex))
                return false;
        }

        return true;
    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is not { Value: not null }) return;

        var entries = new List<VentilationEntry>();
        foreach (var raw in filledElement.Value.Where(v => !v.IsNullOrWhiteSpace()))
        {
            try
            {
                if (TryParseEntry(raw!, out var entry))
                    entries.Add(entry);
            }
            catch (JsonException) { /* Values that can't be read are skipped, so that the PDF still works. */ }
        }

        if (entries.Count == 0) return;
        entries = entries.OrderBy(e => e.Timestamp).ToList();

        // Only parameters with a value get a column.
        var columns = VentilationParameters.All
            .Where(p => entries.Any(e => e.Values.ContainsKey(p.Key)))
            .ToList();

        container.Column(col =>
        {
            col.Item().Text(element.Name).Bold().FontColor(color);

            col.Item().PaddingTop(4).Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.RelativeColumn(2.2f);
                    cols.RelativeColumn(1.6f);
                    foreach (var _ in columns) cols.RelativeColumn();
                });

                table.Header(header =>
                {
                    header.Cell().Element(HeaderCell).Text(Loc("VENT_TIME")).Bold().FontSize(7).FontColor(color);
                    header.Cell().Element(HeaderCell).Text(Loc("VENT_MODE")).Bold().FontSize(7).FontColor(color);

                    foreach (var parameter in columns)
                    {
                        var unit = ParameterRegexes[parameter.Key].Unit;
                        header.Cell().Element(HeaderCell).Text(text =>
                        {
                            text.Span(Loc(parameter.LocKey)).Bold().FontSize(7).FontColor(color);
                            if (!string.IsNullOrEmpty(unit))
                                text.Span($"\n{unit}").FontSize(6).FontColor(color);
                        });
                    }
                });

                foreach (var entry in entries)
                {
                    table.Cell().Element(BodyCell)
                        .Text(entry.Timestamp.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture))
                        .FontSize(7).FontColor(color);
                    table.Cell().Element(BodyCell).Text(entry.Mode).FontSize(7).FontColor(color);

                    foreach (var parameter in columns)
                    {
                        var value = entry.Values.GetValueOrDefault(parameter.Key, string.Empty);
                        table.Cell().Element(BodyCell).Text(value).FontSize(7).FontColor(color);
                    }
                }
            });
        });
    }

    private static IContainer HeaderCell(IContainer c) =>
        c.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(2).PaddingRight(3);

    private static IContainer BodyCell(IContainer c) =>
        c.PaddingVertical(1.5f).PaddingRight(3);
}
