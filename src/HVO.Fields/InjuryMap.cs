using System.Globalization;
using System.Text;
using System.Text.Json;
using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class InjuryMap(Element element, FilledElements? filledElement, bool? draft)
    : Fields(element, filledElement, draft)
{
    public override string Type => "InjuryMap";
    public override bool PreferFullWidth => true;

    private static readonly string[] MarkerColors =
        ["#E53935", "#1E88E5", "#43A047", "#FB8C00", "#8E24AA", "#00ACC1"];

    private static readonly Color[] QuestColors =
    [
        Color.FromHex("#E53935"), Color.FromHex("#1E88E5"), Color.FromHex("#43A047"),
        Color.FromHex("#FB8C00"), Color.FromHex("#8E24AA"), Color.FromHex("#00ACC1")
    ];

    private record InjuryEntry(string Id, double X, double Y, string View, string Text, string? Image);

    public override bool ValidateTemplate()
    {
        return !element.Name.IsNullOrWhiteSpace();
    }

    public override bool ValidateFilledElements()
    {
        if (filledElement is null) return false;

        if (filledElement.Value.All(v => v.IsNullOrWhiteSpace()))
            return !CheckMandeatory();

        try
        {
            var entries = ParseEntries();
            return entries.Count > 0 || !CheckMandeatory();
        }
        catch { return false; }
    }

    private List<InjuryEntry> ParseEntries()
    {
        if (filledElement?.Value == null) return [];

        return filledElement.Value
            .Where(v => !v.IsNullOrWhiteSpace())
            .Select(v =>
            {
                using var doc = JsonDocument.Parse(v!);
                var r = doc.RootElement;
                return new InjuryEntry(
                    r.TryGetProperty("id", out var id) ? id.GetString() ?? Guid.NewGuid().ToString() : Guid.NewGuid().ToString(),
                    r.GetProperty("x").GetDouble(),
                    r.GetProperty("y").GetDouble(),
                    r.TryGetProperty("view", out var view) ? view.GetString() ?? "front" : "front",
                    r.TryGetProperty("text", out var text) ? text.GetString() ?? "" : "",
                    r.TryGetProperty("image", out var img) && img.ValueKind != JsonValueKind.Null ? img.GetString() : null
                );
            })
            .ToList();
    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is not { Value: not null }) return;

        var entries = ParseEntries();
        if (entries.Count == 0) return;

        var frontEntries = entries.Where(e => e.View == "front").ToList();
        var backEntries = entries.Where(e => e.View == "back").ToList();

        const float bodyW = 90f;
        const float bodyH = 180f;

        container.Column(col =>
        {
            col.Item().Text(element.Name).Bold().FontColor(color);

            // Scales down, because there is little space in the history.
            col.Item().PaddingTop(4).Row(row =>
            {
                row.RelativeItem().Column(c =>
                {
                    c.Item().Text(Loc("INJURYMAP_FRONT")).FontSize(7).FontColor(Colors.Grey.Medium);
                    c.Item()
                        .MaxWidth(bodyW)
                        .AspectRatio(bodyW / bodyH, AspectRatioOption.FitWidth)
                        .Svg(size => BuildBodySvg(size.Width, size.Height, "front", frontEntries, entries));
                });

                row.ConstantItem(8);

                row.RelativeItem().Column(c =>
                {
                    c.Item().Text(Loc("INJURYMAP_BACK")).FontSize(7).FontColor(Colors.Grey.Medium);
                    c.Item()
                        .MaxWidth(bodyW)
                        .AspectRatio(bodyW / bodyH, AspectRatioOption.FitWidth)
                        .Svg(size => BuildBodySvg(size.Width, size.Height, "back", backEntries, entries));
                });
            });

            col.Item().PaddingTop(8).Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.ConstantColumn(18);
                    cols.RelativeColumn(4);
                    cols.RelativeColumn(3);
                });

                table.Header(header =>
                {
                    header.Cell().Text("#").Bold().FontSize(8).FontColor(color);
                    header.Cell().Text(Loc("INJURYMAP_DESCRIPTION")).Bold().FontSize(8).FontColor(color);
                    header.Cell().Text(Loc("INJURYMAP_IMAGE")).Bold().FontSize(8).FontColor(color);
                });

                for (int i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    var qColor = QuestColors[i % QuestColors.Length];

                    table.Cell()
                        .Background(qColor)
                        .AlignCenter()
                        .AlignMiddle()
                        .Padding(2)
                        .Text((i + 1).ToString())
                        .FontSize(8)
                        .Bold()
                        .FontColor(Colors.White);

                    table.Cell()
                        .AlignMiddle()
                        .Padding(2)
                        .Text(entry.Text)
                        .FontSize(8)
                        .FontColor(color);

                    if (!string.IsNullOrEmpty(entry.Image))
                    {
                        try
                        {
                            var imageBytes = Convert.FromBase64String(StripDataUrlPrefix(entry.Image));
                            // The order is important, otherwise a long description breaks the layout.
                            table.Cell()
                                .Padding(2)
                                .MaxHeight(55)
                                .Image(imageBytes).FitArea();
                        }
                        catch
                        {
                            table.Cell().Text("").FontSize(8);
                        }
                    }
                    else
                    {
                        table.Cell().Text("").FontSize(8);
                    }
                }
            });
        });
    }

    private static string BuildBodySvg(
        float w, float h,
        string view,
        List<InjuryEntry> viewEntries,
        List<InjuryEntry> allEntries)
    {
        float sx = w / 100f;
        float sy = h / 200f;

        var sb = new StringBuilder();
        sb.Append($"<svg xmlns='http://www.w3.org/2000/svg' width='{F(w)}' height='{F(h)}'>");
        sb.Append($"<rect width='{F(w)}' height='{F(h)}' fill='white'/>");

        // The drawing is based on 100x200.
        float X(float x) => x * sx;
        float Y(float y) => y * sy;
        float R(float r) => r * Math.Min(sx, sy);

        // Head
        sb.Append($"<circle cx='{F(X(50))}' cy='{F(Y(15))}' r='{F(R(12))}' fill='none' stroke='#666' stroke-width='1.2'/>");
        // Neck
        sb.Append($"<rect x='{F(X(44))}' y='{F(Y(27))}' width='{F(12 * sx)}' height='{F(8 * sy)}' fill='none' stroke='#666' stroke-width='1.2'/>");
        // Torso
        sb.Append($"<rect x='{F(X(28))}' y='{F(Y(35))}' width='{F(44 * sx)}' height='{F(65 * sy)}' rx='{F(R(3))}' fill='none' stroke='#666' stroke-width='1.2'/>");
        // Left arm, on the right side in the front view
        sb.Append($"<rect x='{F(X(12))}' y='{F(Y(35))}' width='{F(16 * sx)}' height='{F(55 * sy)}' rx='{F(R(5))}' fill='none' stroke='#666' stroke-width='1.2'/>");
        // Right arm
        sb.Append($"<rect x='{F(X(72))}' y='{F(Y(35))}' width='{F(16 * sx)}' height='{F(55 * sy)}' rx='{F(R(5))}' fill='none' stroke='#666' stroke-width='1.2'/>");
        // Pelvis
        sb.Append($"<rect x='{F(X(28))}' y='{F(Y(100))}' width='{F(44 * sx)}' height='{F(14 * sy)}' rx='{F(R(2))}' fill='none' stroke='#666' stroke-width='1.2'/>");
        // Left leg
        sb.Append($"<rect x='{F(X(30))}' y='{F(Y(114))}' width='{F(18 * sx)}' height='{F(74 * sy)}' rx='{F(R(5))}' fill='none' stroke='#666' stroke-width='1.2'/>");
        // Right leg
        sb.Append($"<rect x='{F(X(52))}' y='{F(Y(114))}' width='{F(18 * sx)}' height='{F(74 * sy)}' rx='{F(R(5))}' fill='none' stroke='#666' stroke-width='1.2'/>");
        // Left foot
        sb.Append($"<ellipse cx='{F(X(39))}' cy='{F(Y(192))}' rx='{F(11 * sx)}' ry='{F(5 * sy)}' fill='none' stroke='#666' stroke-width='1.2'/>");
        // Right foot
        sb.Append($"<ellipse cx='{F(X(61))}' cy='{F(Y(192))}' rx='{F(11 * sx)}' ry='{F(5 * sy)}' fill='none' stroke='#666' stroke-width='1.2'/>");

        if (view == "front")
        {
            // Eyes
            sb.Append($"<circle cx='{F(X(46))}' cy='{F(Y(12))}' r='{F(R(1.5f))}' fill='#666'/>");
            sb.Append($"<circle cx='{F(X(54))}' cy='{F(Y(12))}' r='{F(R(1.5f))}' fill='#666'/>");
            // Mouth curve
            sb.Append($"<path d='M{F(X(46))} {F(Y(18))} Q{F(X(50))} {F(Y(21))} {F(X(54))} {F(Y(18))}' fill='none' stroke='#666' stroke-width='0.8'/>");
        }
        else
        {
            // Back: hair
            sb.Append($"<path d='M{F(X(40))} {F(Y(5))} Q{F(X(50))} {F(Y(3))} {F(X(60))} {F(Y(5))} Q{F(X(58))} {F(Y(15))} {F(X(50))} {F(Y(17))} Q{F(X(42))} {F(Y(15))} {F(X(40))} {F(Y(5))}' fill='#ddd' stroke='#888' stroke-width='0.6'/>");
        }

        float mr = R(6.5f);
        foreach (var entry in viewEntries)
        {
            var globalIndex = allEntries.IndexOf(entry);
            var markerColor = MarkerColors[globalIndex % MarkerColors.Length];
            float cx = (float)(entry.X * w);
            float cy = (float)(entry.Y * h);
            sb.Append($"<circle cx='{F(cx)}' cy='{F(cy)}' r='{F(mr)}' fill='{markerColor}' opacity='0.9'/>");
            sb.Append($"<text x='{F(cx)}' y='{F(cy)}' font-size='{F(mr * 1.1f)}' font-family='Lato' font-weight='bold' fill='white' text-anchor='middle' dominant-baseline='central'>{globalIndex + 1}</text>");
        }

        sb.Append("</svg>");
        return sb.ToString();
    }

    private static string F(float v) => v.ToString("F2", CultureInfo.InvariantCulture);

    private static string StripDataUrlPrefix(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var idx = value.IndexOf("base64,", StringComparison.OrdinalIgnoreCase);
        return idx >= 0 ? value[(idx + 7)..] : value.Trim();
    }
}
