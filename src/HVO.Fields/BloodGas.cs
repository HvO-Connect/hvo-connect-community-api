using System.Globalization;
using System.Text.Json;
using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

// Blood gas values over time, one JSON entry per sample: {"timestamp", "sampleType", "oxygenDelivery",
// "temperatureCorrected", "<parameter>": "<value>", "<parameter>Unit": "<unit>"}.
// Parameters, units and limits come from BloodGasCatalog. Values are printed as entered, nothing is calculated.
public class BloodGas(Element element, FilledElements? filledElement, bool? draft)
    : Fields(element, filledElement, draft)
{
    public override string Type => "BloodGas";
    public override bool PreferFullWidth => true;

    private const string TimestampKey = "timestamp";
    private const string SampleTypeKey = "sampleType";
    private const string OxygenDeliveryKey = "oxygenDelivery";
    private const string TemperatureCorrectedKey = "temperatureCorrected";
    private const string UnitSuffix = "Unit";
    private const string TemperatureKey = "temperature";

    // More columns don't fit on a page.
    private const int SamplesPerBlock = 6;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed class SampleEntry
    {
        public DateTime Timestamp { get; set; }
        public string? SampleType { get; set; }
        public string? OxygenDelivery { get; set; }
        public bool TemperatureCorrected { get; set; }

        // Value and unit for each parameter
        public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Units { get; } = new(StringComparer.Ordinal);
    }

    public override bool ValidateTemplate()
    {
        try
        {
            return !element.Name.IsNullOrWhiteSpace() && TryParseAllowedParameters(out _);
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

            if (!TryParseAllowedParameters(out var allowedParameters))
                return false;

            foreach (var raw in filledElement.Value.Where(v => !v.IsNullOrWhiteSpace()))
            {
                if (!TryParseEntry(raw!, out var entry) || !IsValidEntry(entry, allowedParameters))
                    return false;
            }

            return true;
        }
        catch { return false; }
    }

    // Without options, all parameters are allowed.
    private bool TryParseAllowedParameters(out HashSet<string> allowedParameters)
    {
        allowedParameters = new HashSet<string>(StringComparer.Ordinal);

        if (element.Options is not { Count: > 0 })
        {
            allowedParameters.UnionWith(BloodGasCatalog.Parameters.Select(p => p.Key));
            return true;
        }

        foreach (var raw in element.Options)
        {
            if (raw.IsNullOrWhiteSpace())
                return false;

            var option = JsonSerializer.Deserialize<BloodGasParameterOption>(raw, JsonOptions);
            if (option is null
                || !string.Equals(option.Type?.Trim(), BloodGasParameterOption.ParameterType, StringComparison.OrdinalIgnoreCase))
                return false;

            var parameter = BloodGasCatalog.FindParameter(option.Name);
            if (parameter is null || !allowedParameters.Add(parameter.Key))
                return false;

            // The parameter must offer this unit.
            if (!option.Unit.IsNullOrWhiteSpace() && parameter.FindUnit(option.Unit!.Trim()) is null)
                return false;
        }

        return true;
    }

    private static bool TryParseEntry(string raw, out SampleEntry entry)
    {
        entry = new SampleEntry();

        using var doc = JsonDocument.Parse(raw);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            return false;

        // "po2" and "pO2" are the same parameter.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var property in doc.RootElement.EnumerateObject())
        {
            if (!seen.Add(property.Name))
                return false;

            var value = property.Value;

            if (string.Equals(property.Name, TemperatureCorrectedKey, StringComparison.OrdinalIgnoreCase))
            {
                if (value.ValueKind is JsonValueKind.True)
                    entry.TemperatureCorrected = true;
                else if (value.ValueKind is not (JsonValueKind.False or JsonValueKind.Null))
                    return false;
                continue;
            }

            // Null and "" mean that nothing was entered. Numbers are sent as strings.
            if (value.ValueKind == JsonValueKind.Null)
                continue;
            if (value.ValueKind != JsonValueKind.String)
                return false;

            if (string.Equals(property.Name, TimestampKey, StringComparison.OrdinalIgnoreCase))
            {
                if (!LocalDateTimeParser.TryParseDateTimeOrDate(value.GetString(), out var timestamp))
                    return false;
                entry.Timestamp = timestamp;
                continue;
            }

            var text = value.GetString()!.Trim();
            if (text.Length == 0)
                continue;

            if (string.Equals(property.Name, SampleTypeKey, StringComparison.OrdinalIgnoreCase))
                entry.SampleType = text;
            else if (string.Equals(property.Name, OxygenDeliveryKey, StringComparison.OrdinalIgnoreCase))
                entry.OxygenDelivery = text;
            else if (BloodGasCatalog.FindParameter(property.Name) is { } parameter)
                entry.Values[parameter.Key] = text;
            else if (property.Name.EndsWith(UnitSuffix, StringComparison.OrdinalIgnoreCase)
                     && BloodGasCatalog.FindParameter(property.Name[..^UnitSuffix.Length]) is { } unitParameter)
                entry.Units[unitParameter.Key] = text;
            else
                return false; // Unknown parameter
        }

        return true;
    }

    private static bool IsValidEntry(SampleEntry entry, HashSet<string> allowedParameters)
    {
        if (entry.Timestamp == default || BloodGasCatalog.FindSampleType(entry.SampleType) is null)
            return false;

        if (entry.OxygenDelivery is not null && BloodGasCatalog.FindOxygenDelivery(entry.OxygenDelivery) is null)
            return false;

        // A unit without a value is allowed.
        foreach (var (key, unit) in entry.Units)
        {
            if (!allowedParameters.Contains(key) || BloodGasCatalog.FindParameter(key)!.FindUnit(unit) is null)
                return false;
        }

        var hasMeasuredValue = false;
        foreach (var (key, value) in entry.Values)
        {
            if (!allowedParameters.Contains(key))
                return false;

            var parameter = BloodGasCatalog.FindParameter(key)!;
            var unit = ResolveUnit(entry, parameter);
            if (unit is null || !unit.Matcher.IsMatch(value))
                return false;

            hasMeasuredValue |= parameter.Group != BloodGasCatalog.ContextGroup;
        }

        // A correction needs the temperature.
        if (entry.TemperatureCorrected && !entry.Values.ContainsKey(TemperatureKey))
            return false;

        // At least one value is needed.
        return hasMeasuredValue;
    }

    private static BloodGasCatalog.Unit? ResolveUnit(SampleEntry entry, BloodGasCatalog.Parameter parameter) =>
        entry.Units.TryGetValue(parameter.Key, out var symbol) ? parameter.FindUnit(symbol)
        : parameter.Units.Count == 1 ? parameter.Units[0]
        : null;

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is not { Value: not null }) return;

        var entries = new List<SampleEntry>();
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

        // Parameters are rows and samples are columns. Every block has the same rows.
        var rows = BloodGasCatalog.Parameters.Where(p => entries.Any(e => e.Values.ContainsKey(p.Key))).ToList();
        var showDelivery = entries.Any(e => e.OxygenDelivery is not null);
        var anyCorrected = entries.Any(e => e.TemperatureCorrected);

        container.Column(col =>
        {
            col.Item().Text(element.Name).Bold().FontColor(color);

            foreach (var block in entries.Chunk(SamplesPerBlock))
                col.Item().PaddingTop(4).Element(c => ComposeBlock(c, block, rows, showDelivery, color));

            if (anyCorrected)
                col.Item().PaddingTop(2).Text(Loc("BGA_LEGEND_CORRECTED")).FontSize(6).Italic().FontColor(color);
        });
    }

    private void ComposeBlock(IContainer container, SampleEntry[] block, List<BloodGasCatalog.Parameter> rows,
        bool showDelivery, Color color)
    {
        container.Table(table =>
        {
            table.ColumnsDefinition(cols =>
            {
                cols.RelativeColumn(2.2f);
                // Always the same number of columns, so that all blocks line up.
                for (var i = 0; i < SamplesPerBlock; i++) cols.RelativeColumn();
            });

            table.Header(header =>
            {
                header.Cell().Element(HeaderCell).Text(Loc("BGA_COL_TIME")).Bold().FontSize(7).FontColor(color);
                foreach (var entry in block)
                    header.Cell().Element(HeaderCell)
                        .Text(entry.Timestamp.ToString("dd.MM.yyyy\nHH:mm", CultureInfo.InvariantCulture))
                        .Bold().FontSize(7).FontColor(color);
                FillEmptyCells(() => header.Cell(), block.Length, HeaderCell);
            });

            void Row(string label, Func<SampleEntry, string> cellText)
            {
                table.Cell().Element(BodyCell).Text(label).FontSize(7).FontColor(color);
                foreach (var entry in block)
                    table.Cell().Element(BodyCell).Text(cellText(entry)).FontSize(7).FontColor(color);
                FillEmptyCells(() => table.Cell(), block.Length, BodyCell);
            }

            Row(Loc("BGA_COL_SAMPLE_TYPE"), e => OptionLabel(BloodGasCatalog.FindSampleType(e.SampleType), e.SampleType));

            foreach (var group in BloodGasCatalog.Groups)
            {
                var groupRows = rows.Where(p => p.Group == group.Key).ToList();
                // The oxygen delivery belongs to the first group.
                var withDelivery = showDelivery && group.Key == BloodGasCatalog.ContextGroup;
                if (groupRows.Count == 0 && !withDelivery)
                    continue;

                table.Cell().ColumnSpan(SamplesPerBlock + 1).Element(GroupCell)
                    .Text(Loc(group.LabelKey)).Bold().FontSize(7).FontColor(color);

                if (withDelivery)
                    Row(Loc("BGA_COL_OXYGEN_DELIVERY"), e => OptionLabel(BloodGasCatalog.FindOxygenDelivery(e.OxygenDelivery), e.OxygenDelivery));

                foreach (var parameter in groupRows)
                {
                    // Next to the name if all samples have the same unit, otherwise next to each value.
                    var units = block.Where(e => e.Values.ContainsKey(parameter.Key))
                        .Select(e => ResolveUnit(e, parameter)?.Symbol ?? string.Empty)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    var sharedUnit = units.Count == 1 ? units[0] : null;

                    var label = sharedUnit is { Length: > 0 } ? $"{Loc(parameter.LabelKey)} [{sharedUnit}]" : Loc(parameter.LabelKey);
                    Row(label, e => CellText(e, parameter, sharedUnit));
                }
            }
        });
    }

    private string CellText(SampleEntry entry, BloodGasCatalog.Parameter parameter, string? sharedUnit)
    {
        if (!entry.Values.TryGetValue(parameter.Key, out var value))
            return string.Empty;

        if (sharedUnit is null && ResolveUnit(entry, parameter)?.Symbol is { Length: > 0 } unit)
            value = $"{value} {unit}";

        if (parameter.Key == TemperatureKey && entry.TemperatureCorrected)
            value = $"{value} {Loc("BGA_CORRECTED_SHORT")}";

        return value;
    }

    // Unknown values are shown unchanged.
    private string OptionLabel(BloodGasCatalog.Option? option, string? raw) =>
        option is null ? raw ?? string.Empty : Loc(option.LabelKey);

    private static void FillEmptyCells(Func<IContainer> cell, int used, Func<IContainer, IContainer> style)
    {
        for (var i = used; i < SamplesPerBlock; i++)
            cell().Element(style);
    }

    private static IContainer HeaderCell(IContainer c) =>
        c.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(2).PaddingRight(3);

    private static IContainer BodyCell(IContainer c) =>
        c.PaddingVertical(1.5f).PaddingRight(3);

    private static IContainer GroupCell(IContainer c) =>
        c.PaddingTop(3).PaddingBottom(1).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten3);
}
