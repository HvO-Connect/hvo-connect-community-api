using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HVO.Domain;
using HVO.Domain.Data;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class MeasurementTimeSeries(Element element, FilledElements? filledElement, bool? draft)
    : Fields(element, filledElement, draft)
{
    public override string Type => "MeasurementTimeSeries";
    public override bool PreferFullWidth => true;

    private static readonly List<string> AllowedTypes =
    [
        "Heartrate", "Puls", "SPO2", "Temperature", "NIBP", "IBP",
        "Sys", "Dia", "SPCO", "etCO2", "BZ", "AF"
    ];

    private static readonly string[] LineColors =
        ["#FF0000", "#1E64DC", "#00A050", "#E68200", "#8C00C8", "#00A0B4"];

    private static readonly Color[] QuestColors =
    [
        Color.FromHex("#FF0000"), Color.FromHex("#1E64DC"), Color.FromHex("#00A050"),
        Color.FromHex("#E68200"), Color.FromHex("#8C00C8"), Color.FromHex("#00A0B4")
    ];

    // These values contain two numbers ("120/80").
    private static bool IsBloodPressure(string type) => type is "NIBP" or "IBP";

    public override bool ValidateTemplate()
    {
        try
        {
            if (element.Options is null || element.Name.IsNullOrWhiteSpace())
                return false;

            var optionClasses = convertToOptionClasses();
            return optionClasses.Count > 0 && optionClasses.All(x => AllowedTypes.Contains(x.Type));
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

            var optionClasses = convertToOptionClasses();
            var allowedTypes = optionClasses.Select(o => o.Type).ToHashSet();
            var entries = ParseEntries();

            if (entries.Count == 0 && CheckMandeatory())
                return false;

            foreach (var entry in entries)
            {
                if (!allowedTypes.Contains(entry.Type))
                    return false;

                if (string.IsNullOrWhiteSpace(entry.Value))
                    return false;

                var regexDef = Regexes.GetRegexes().Find(r => r.Name == entry.Type);
                if (regexDef != null && !Regex.IsMatch(entry.Value, regexDef.Regex))
                    return false;
            }

            return true;
        }
        catch { return false; }
    }

    private List<MeasurementTimeSeriesEntry> ParseEntries()
    {
        if (filledElement?.Value == null) return [];

        return filledElement.Value
            .Where(v => !v.IsNullOrWhiteSpace())
            .Select(v => JsonSerializer.Deserialize<MeasurementTimeSeriesEntry>(v!,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }))
            .Where(e => e != null)
            .Cast<MeasurementTimeSeriesEntry>()
            .OrderBy(e => e.Timestamp)
            .ToList();
    }

    // Blood pressure has two lines.

    private record ChartSeries(string Label, List<(DateTime Ts, double Val)> Points);

    private static List<ChartSeries> BuildChartSeries(
        List<MeasurementTimeSeriesEntry> entries,
        List<OptionClass> optionClasses)
    {
        var result = new List<ChartSeries>();
        var types = entries.Select(e => e.Type).Distinct().ToList();

        foreach (var type in types)
        {
            var displayName = optionClasses.FirstOrDefault(o => o.Type == type)?.Name ?? type;
            var typeEntries = entries.Where(e => e.Type == type).OrderBy(e => e.Timestamp).ToList();

            if (IsBloodPressure(type))
            {
                var sysPoints = typeEntries
                    .Select(e => (e.Timestamp, v: ParseFirstNumber(e.Value)))
                    .Where(x => x.v.HasValue)
                    .Select(x => (x.Timestamp, x.v!.Value))
                    .ToList();
                if (sysPoints.Count > 0)
                    result.Add(new ChartSeries($"{displayName} sys", sysPoints));

                var diaPoints = typeEntries
                    .Select(e => (e.Timestamp, v: ParseSecondNumber(e.Value)))
                    .Where(x => x.v.HasValue)
                    .Select(x => (x.Timestamp, x.v!.Value))
                    .ToList();
                if (diaPoints.Count > 0)
                    result.Add(new ChartSeries($"{displayName} dia", diaPoints));
            }
            else
            {
                var points = typeEntries
                    .Select(e => (e.Timestamp, v: ParseFirstNumber(e.Value)))
                    .Where(x => x.v.HasValue)
                    .Select(x => (x.Timestamp, x.v!.Value))
                    .ToList();
                if (points.Count > 0)
                    result.Add(new ChartSeries(displayName, points));
            }
        }

        return result;
    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is not { Value: not null }) return;

        var entries = ParseEntries();
        if (entries.Count == 0) return;

        var optionClasses = convertToOptionClasses();
        var seriesList = BuildChartSeries(entries, optionClasses);

        var allValues = seriesList.SelectMany(s => s.Points.Select(p => p.Val)).ToList();
        float yMin = 0, yMax = 100;
        if (allValues.Count > 0)
        {
            yMin = (float)Math.Floor(allValues.Min() * 0.9);
            yMax = (float)Math.Ceiling(allValues.Max() * 1.1);
            if (Math.Abs(yMax - yMin) < 1f) { yMin -= 5; yMax += 5; }
        }

        var minTime = entries.Min(e => e.Timestamp);
        var maxTime = entries.Max(e => e.Timestamp);
        double timeRange = (maxTime - minTime).TotalSeconds;
        if (timeRange == 0) timeRange = 60;
        int xSteps = Math.Min(Math.Max(entries.Count - 1, 1), 5);

        const float chartHeight = 115f;
        const float yLabelWidth = 34f;

        container.Column(col =>
        {
            col.Item().Text(element.Name).Bold().FontColor(color);

            col.Item().Height(chartHeight).Row(row =>
            {
                row.ConstantItem(yLabelWidth).Column(yCol =>
                {
                    float slotH = chartHeight / 5f;
                    for (int i = 4; i >= 0; i--)
                    {
                        float val = yMin + (yMax - yMin) * i / 4f;
                        var item = yCol.Item().Height(slotH).AlignRight();
                        var aligned = i == 4 ? item.AlignTop() : i == 0 ? item.AlignBottom() : item.AlignMiddle();
                        aligned.Text(((int)val).ToString()).FontSize(7).FontColor(Colors.Grey.Medium);
                    }
                });

                row.RelativeItem().Svg(size =>
                    BuildChartSvg(size.Width, size.Height, seriesList, yMin, yMax, timeRange, xSteps, minTime));
            });

            col.Item().PaddingLeft(yLabelWidth).Row(xRow =>
            {
                for (int i = 0; i <= xSteps; i++)
                {
                    var label = minTime.AddSeconds(timeRange * i / xSteps).ToString("HH:mm");
                    var cell = xRow.RelativeItem();
                    var aligned = i == 0 ? cell.AlignLeft() : i == xSteps ? cell.AlignRight() : cell.AlignCenter();
                    aligned.Text(label).FontSize(7).FontColor(Colors.Grey.Medium);
                }
            });

            col.Item().PaddingLeft(yLabelWidth).PaddingTop(5).Text(text =>
            {
                for (int si = 0; si < seriesList.Count; si++)
                {
                    if (si > 0) text.Span("   ").FontSize(7);
                    // Drawn, because the font has no "━".
                    text.Element(TextInjectedElementAlignment.AboveBaseline).PaddingBottom(2).Width(10).Height(1.5f)
                        .Background(QuestColors[si % QuestColors.Length]);
                    text.Span($" {seriesList[si].Label}").FontSize(7).FontColor(color);
                }
            });

            col.Item().PaddingTop(4).Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.RelativeColumn(2);
                    cols.RelativeColumn();
                    cols.RelativeColumn();
                });

                table.Header(header =>
                {
                    header.Cell().Text("Zeitpunkt").Bold().FontSize(8).FontColor(color);
                    header.Cell().Text("Typ").Bold().FontSize(8).FontColor(color);
                    header.Cell().Text("Wert").Bold().FontSize(8).FontColor(color);
                });

                foreach (var entry in entries)
                {
                    var displayName = optionClasses.FirstOrDefault(o => o.Type == entry.Type)?.Name ?? entry.Type;
                    var unit = Regexes.GetRegexes().Find(r => r.Name == entry.Type)?.Unit ?? string.Empty;
                    var displayValue = string.IsNullOrEmpty(unit) ? entry.Value : $"{entry.Value} {unit}";

                    table.Cell().Text(LocalDateTimeParser.FormatDateTime(entry.Timestamp)).FontSize(8).FontColor(color);
                    table.Cell().Text(displayName).FontSize(8).FontColor(color);
                    table.Cell().Text(displayValue).FontSize(8).FontColor(color);
                }
            });
        });
    }

    private static string BuildChartSvg(
        float width, float height,
        List<ChartSeries> seriesList,
        float yMin, float yMax,
        double timeRange, int xSteps,
        DateTime minTime)
    {
        const float ml = 2f, mr = 2f, mt = 4f, mb = 4f;
        float cw = width - ml - mr;
        float ch = height - mt - mb;

        var sb = new StringBuilder();
        sb.Append($"<svg xmlns='http://www.w3.org/2000/svg' width='{F(width)}' height='{F(height)}'>");
        sb.Append($"<rect width='{F(width)}' height='{F(height)}' fill='white'/>");

        for (int i = 0; i <= 4; i++)
        {
            float y = mt + ch - ch * i / 4f;
            sb.Append($"<line x1='{F(ml)}' y1='{F(y)}' x2='{F(ml + cw)}' y2='{F(y)}' stroke='#c8c8c8' stroke-width='0.5'/>");
        }
        for (int i = 0; i <= xSteps; i++)
        {
            float x = ml + cw * i / xSteps;
            sb.Append($"<line x1='{F(x)}' y1='{F(mt)}' x2='{F(x)}' y2='{F(mt + ch)}' stroke='#c8c8c8' stroke-width='0.5'/>");
        }

        sb.Append($"<line x1='{F(ml)}' y1='{F(mt)}' x2='{F(ml)}' y2='{F(mt + ch)}' stroke='#333333' stroke-width='1'/>");
        sb.Append($"<line x1='{F(ml)}' y1='{F(mt + ch)}' x2='{F(ml + cw)}' y2='{F(mt + ch)}' stroke='#333333' stroke-width='1'/>");

        for (int si = 0; si < seriesList.Count; si++)
        {
            var series = seriesList[si];
            var lineColor = LineColors[si % LineColors.Length];

            var pts = new List<string>();
            foreach (var (ts, val) in series.Points)
            {
                float x = ml + (float)((ts - minTime).TotalSeconds / timeRange) * cw;
                float y = mt + ch - (float)((val - yMin) / (yMax - yMin)) * ch;
                pts.Add($"{F(x)},{F(y)}");
            }

            if (pts.Count >= 2)
                sb.Append($"<polyline points='{string.Join(" ", pts)}' fill='none' stroke='{lineColor}' stroke-width='1.5'/>");

            foreach (var (ts, val) in series.Points)
            {
                float x = ml + (float)((ts - minTime).TotalSeconds / timeRange) * cw;
                float y = mt + ch - (float)((val - yMin) / (yMax - yMin)) * ch;
                sb.Append($"<circle cx='{F(x)}' cy='{F(y)}' r='2.5' fill='{lineColor}'/>");
            }
        }

        sb.Append("</svg>");
        return sb.ToString();
    }

    private static string F(float v) => v.ToString("F2", CultureInfo.InvariantCulture);

    private static double? ParseFirstNumber(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var match = Regex.Match(value, @"\d+([.,]\d+)?");
        if (match.Success && double.TryParse(
                match.Value.Replace(',', '.'),
                NumberStyles.Any, CultureInfo.InvariantCulture, out var d))
            return d;
        return null;
    }

    // "120/80" returns 80.
    private static double? ParseSecondNumber(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var slashIdx = value.IndexOf('/');
        if (slashIdx < 0) return null;
        var after = value[(slashIdx + 1)..];
        var match = Regex.Match(after, @"\d+([.,]\d+)?");
        if (match.Success && double.TryParse(
                match.Value.Replace(',', '.'),
                NumberStyles.Any, CultureInfo.InvariantCulture, out var d))
            return d;
        return null;
    }
}
