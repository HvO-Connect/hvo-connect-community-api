using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using System.Text.Json;
using System.IO;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Formats.Png;

namespace HVO.Fields;

public class Signature(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    public override string Type => "Signature";
    public override bool PreferFullWidth => true;
    public override bool ValidateTemplate()
    {
        return !element.Name.IsNullOrWhiteSpace() || !element.ID.IsNullOrWhiteSpace();
    }

    public override bool ValidateFilledElements()
    {
        if (filledElement is null)
        {
            return false;
        }
        if (filledElement.Value.Count > 1)
        {
            return false;
        }
        if (filledElement.Value.FirstOrDefault().IsNullOrWhiteSpace())
        {
            return !CheckMandeatory();
        }

        var raw = filledElement.Value.FirstOrDefault()!;

        // Format: {"w":int,"h":int,"b":"base64..."}
        if (TryParsePackedSignature(raw, out var w, out var h, out var packedBytes))
        {
            if (w <= 0 || h <= 0)
                return false;
            // 50 KB, the largest signature of the app
            const int maxPixels = 409_600;
            if ((long)w * h > maxPixels)
                return false;

            var expected = (int)Math.Ceiling(w * h / 8.0);
            if (packedBytes == null || packedBytes.Length < expected)
                return false;

            return true;
        }

        var base64 = StripBase64Prefix(raw);
        try
        {
            Convert.FromBase64String(base64);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public override void Compose(IContainer container, QuestPDF.Infrastructure.Color color)
    {
        if (filledElement is { Value: not null })
        {
            var raw = filledElement.Value.FirstOrDefault()!;

            if (TryParsePackedSignature(raw, out var w, out var h, out var packedBytes))
            {
                try
                {
                    using var img = new Image<Rgba32>(w, h);
                    for (var y = 0; y < h; y++)
                    {
                        for (var x = 0; x < w; x++)
                        {
                            var bitIndex = y * w + x;
                            var byteIndex = bitIndex / 8;
                            var bitInByte = 7 - (bitIndex % 8);
                            var set = ((packedBytes[byteIndex] >> bitInByte) & 1) == 1;
                            img[x, y] = set ? new Rgba32(0, 0, 0) : new Rgba32(255, 255, 255);
                        }
                    }

                    using var ms = new MemoryStream();
                    img.Save(ms, new PngEncoder());
                    var imageBytes = ms.ToArray();

                    ComposeLabelAbove(container, color, body =>
                        body.Border((float)0.5)
                            .BorderColor(Colors.Black)
                            .ShrinkVertical()
                            .Padding(3)
                            .Image(imageBytes));
                    return;
                }
                catch
                {
                }
            }

            var base64 = StripBase64Prefix(raw);
            try
            {
                var imageBytes = Convert.FromBase64String(base64);
                ComposeLabelAbove(container, color, body =>
                    body.Border((float)0.5)
                        .BorderColor(Colors.Black)
                        .ShrinkVertical()
                        .Padding(3)
                        .Image(imageBytes));
                return;
            }
            catch
            {
                // A broken signature is shown as an empty box.
                ComposeLabelAbove(container, color, body =>
                    body.Border((float)0.5)
                        .BorderColor(Colors.Black)
                        .Height(60)
                        .Padding(3)
                        .AlignMiddle()
                        .AlignCenter()
                        .Text(" "));
                return;
            }
        }
    }

    private static string StripBase64Prefix(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var s = value.Trim();
        var marker = "base64,";
        var idx = s.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            return s.Substring(idx + marker.Length);
        }
        return s;
    }

    private static bool TryParsePackedSignature(string? raw, out int w, out int h, out byte[]? packedBytes)
    {
        w = 0; h = 0; packedBytes = null;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var s = raw.Trim();
        if (!s.StartsWith('{')) return false;
        try
        {
            using var doc = JsonDocument.Parse(s);
            var root = doc.RootElement;
            if (!root.TryGetProperty("w", out var wEl) || !root.TryGetProperty("h", out var hEl) || !root.TryGetProperty("b", out var bEl))
                return false;
            w = wEl.GetInt32();
            h = hEl.GetInt32();
            var b = bEl.GetString() ?? string.Empty;
            var marker = "base64,";
            var idx = b.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            var base64 = idx >= 0 ? b.Substring(idx + marker.Length) : b;
            packedBytes = Convert.FromBase64String(base64);
            return true;
        }
        catch
        {
            return false;
        }
    }
}