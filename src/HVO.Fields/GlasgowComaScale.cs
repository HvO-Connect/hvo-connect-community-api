using System.Globalization;
using System.Text;
using System.Text.Json;
using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class GlasgowComaScale(Element element, FilledElements? filledElement, bool? draft)
    : Fields(element, filledElement, draft)
{
    public override string Type => "GlasgowComaScale";
    public override bool PreferFullWidth => true;

    private static readonly HashSet<string> AllowedEye = new(StringComparer.OrdinalIgnoreCase) { "1", "2", "3", "4", GcsEntry.EyeNotAssessable };
    private static readonly HashSet<string> AllowedVerbal = new(StringComparer.OrdinalIgnoreCase) { "1", "2", "3", "4", "5", GcsEntry.VerbalNotAssessable };
    private static readonly HashSet<string> AllowedMotor = new(StringComparer.Ordinal) { "1", "2", "3", "4", "5", "6" };

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    // The axis is fixed, so that protocols can be compared. It starts at 0, because "T" and "C" can lead to less than
    // 3 points.
    private const int AxisMax = 15;
    private const int AxisStep = 3;
    private const int AxisIntervals = AxisMax / AxisStep;
    private const string LineColor = "#1E64DC";

    public override bool ValidateTemplate() => !element.Name.IsNullOrWhiteSpace();

    public override bool ValidateFilledElements()
    {
        try
        {
            if (filledElement is null)
                return false;

            if (filledElement.Value.All(v => v.IsNullOrWhiteSpace()))
                return !CheckMandeatory();

            var entries = ParseEntries();

            if (entries.Count == 0)
                return !CheckMandeatory();

            return entries.All(IsValidEntry);
        }
        catch { return false; }
    }

    private static bool IsValidEntry(GcsEntry entry)
    {
        if (entry.Timestamp == default)
            return false;

        return AllowedEye.Contains(entry.Eye.Trim())
            && AllowedVerbal.Contains(entry.Verbal.Trim())
            && AllowedMotor.Contains(entry.Motor.Trim());
    }

    private List<GcsEntry> ParseEntries()
    {
        if (filledElement?.Value == null) return [];

        return filledElement.Value
            .Where(v => !v.IsNullOrWhiteSpace())
            .Select(v => JsonSerializer.Deserialize<GcsEntry>(v!, JsonOptions))
            .Where(e => e != null)
            .Cast<GcsEntry>()
            .OrderBy(e => e.Timestamp)
            .ToList();
    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is not { Value: not null }) return;

        var entries = ParseEntries();
        if (entries.Count == 0) return;

        var minTime = entries[0].Timestamp;
        var maxTime = entries[^1].Timestamp;
        var timeRange = (maxTime - minTime).TotalSeconds;
        if (timeRange == 0) timeRange = 60;
        var xSteps = Math.Min(Math.Max(entries.Count - 1, 1), 5);

        var anyNotAssessable = entries.Any(e => e.IsEyeNotAssessable() || e.IsVerbalNotAssessable());

        const float chartHeight = 115f;
        const float yLabelWidth = 34f;
        const float marginY = 4f;
        var intervalHeight = (chartHeight - 2 * marginY) / AxisIntervals;

        container.Column(col =>
        {
            col.Item().Text(element.Name).Bold().FontColor(color);

            col.Item().Height(chartHeight).Row(row =>
            {
                // The labels are next to the grid lines.
                row.ConstantItem(yLabelWidth).Column(yCol =>
                {
                    for (var i = AxisIntervals; i >= 0; i--)
                    {
                        var isEdge = i == AxisIntervals || i == 0;
                        var item = yCol.Item().Height(isEdge ? marginY + intervalHeight / 2 : intervalHeight).AlignRight();
                        var aligned = i == AxisIntervals ? item.AlignTop() : i == 0 ? item.AlignBottom() : item.AlignMiddle();
                        aligned.Text((i * AxisStep).ToString(CultureInfo.InvariantCulture)).FontSize(7).FontColor(Colors.Grey.Medium);
                    }
                });

                row.RelativeItem().Svg(size =>
                    BuildChartSvg(size.Width, size.Height, marginY, entries, minTime, timeRange, xSteps));
            });

            col.Item().PaddingLeft(yLabelWidth).Row(xRow =>
            {
                for (var i = 0; i <= xSteps; i++)
                {
                    var label = minTime.AddSeconds(timeRange * i / xSteps).ToString("HH:mm", CultureInfo.InvariantCulture);
                    var cell = xRow.RelativeItem();
                    var aligned = i == 0 ? cell.AlignLeft() : i == xSteps ? cell.AlignRight() : cell.AlignCenter();
                    aligned.Text(label).FontSize(7).FontColor(Colors.Grey.Medium);
                }
            });

            if (anyNotAssessable)
            {
                // Drawn, because the font has no "○".
                col.Item().PaddingLeft(yLabelWidth).PaddingTop(3).Text(text =>
                {
                    text.Element(TextInjectedElementAlignment.AboveBaseline).Width(6).Height(6).Svg(
                        $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 6 6'><circle cx='3' cy='3' r='2.4' fill='white' stroke='{LineColor}' stroke-width='1'/></svg>");
                    text.Span($" {Loc("GCS_LEGEND_NOT_ASSESSABLE")}").FontSize(7).FontColor(color);
                });
            }

            col.Item().PaddingTop(4).Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.RelativeColumn(2);
                    cols.RelativeColumn();
                    cols.RelativeColumn();
                    cols.RelativeColumn();
                    cols.RelativeColumn();
                });

                table.Header(header =>
                {
                    header.Cell().Text(Loc("GCS_TIME")).Bold().FontSize(8).FontColor(color);
                    header.Cell().Text(Loc("GCS_EYE")).Bold().FontSize(8).FontColor(color);
                    header.Cell().Text(Loc("GCS_VERBAL")).Bold().FontSize(8).FontColor(color);
                    header.Cell().Text(Loc("GCS_MOTOR")).Bold().FontSize(8).FontColor(color);
                    header.Cell().Text(Loc("GCS_TOTAL")).Bold().FontSize(8).FontColor(color);
                });

                foreach (var entry in entries)
                {
                    table.Cell().Text(entry.Timestamp.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)).FontSize(8).FontColor(color);
                    table.Cell().Text(entry.Eye.Trim().ToUpperInvariant()).FontSize(8).FontColor(color);
                    table.Cell().Text(entry.Verbal.Trim().ToUpperInvariant()).FontSize(8).FontColor(color);
                    table.Cell().Text(entry.Motor.Trim()).FontSize(8).FontColor(color);
                    table.Cell().Text(entry.FormatTotal()).Bold().FontSize(8).FontColor(color);
                }
            });
        });
    }

    private static string BuildChartSvg(
        float width, float height, float marginY,
        List<GcsEntry> entries, DateTime minTime, double timeRange, int xSteps)
    {
        const float ml = 2f, mr = 2f;
        var cw = width - ml - mr;
        var ch = height - 2 * marginY;

        float X(DateTime ts) => ml + (float)((ts - minTime).TotalSeconds / timeRange) * cw;
        float Y(int total) => marginY + ch - ch * total / AxisMax;

        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"<svg xmlns='http://www.w3.org/2000/svg' width='{F(width)}' height='{F(height)}'>");
        sb.Append(CultureInfo.InvariantCulture, $"<rect width='{F(width)}' height='{F(height)}' fill='white'/>");

        for (var i = 0; i <= AxisIntervals; i++)
        {
            var y = Y(i * AxisStep);
            sb.Append(CultureInfo.InvariantCulture, $"<line x1='{F(ml)}' y1='{F(y)}' x2='{F(ml + cw)}' y2='{F(y)}' stroke='#c8c8c8' stroke-width='0.5'/>");
        }
        for (var i = 0; i <= xSteps; i++)
        {
            var x = ml + cw * i / xSteps;
            sb.Append(CultureInfo.InvariantCulture, $"<line x1='{F(x)}' y1='{F(marginY)}' x2='{F(x)}' y2='{F(marginY + ch)}' stroke='#c8c8c8' stroke-width='0.5'/>");
        }

        sb.Append(CultureInfo.InvariantCulture, $"<line x1='{F(ml)}' y1='{F(marginY)}' x2='{F(ml)}' y2='{F(marginY + ch)}' stroke='#333333' stroke-width='1'/>");
        sb.Append(CultureInfo.InvariantCulture, $"<line x1='{F(ml)}' y1='{F(marginY + ch)}' x2='{F(ml + cw)}' y2='{F(marginY + ch)}' stroke='#333333' stroke-width='1'/>");

        if (entries.Count >= 2)
        {
            var pts = string.Join(" ", entries.Select(e => $"{F(X(e.Timestamp))},{F(Y(e.ScoredSum()))}"));
            sb.Append(CultureInfo.InvariantCulture, $"<polyline points='{pts}' fill='none' stroke='{LineColor}' stroke-width='1.5'/>");
        }

        // Points with "T" or "C" are drawn hollow.
        foreach (var e in entries)
        {
            var notAssessable = e.IsEyeNotAssessable() || e.IsVerbalNotAssessable();
            var fill = notAssessable ? "white" : LineColor;
            sb.Append(CultureInfo.InvariantCulture, $"<circle cx='{F(X(e.Timestamp))}' cy='{F(Y(e.ScoredSum()))}' r='2.5' fill='{fill}' stroke='{LineColor}' stroke-width='1'/>");
        }

        sb.Append("</svg>");
        return sb.ToString();
    }

    private static string F(float v) => v.ToString("F2", CultureInfo.InvariantCulture);
}
