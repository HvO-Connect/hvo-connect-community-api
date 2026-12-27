using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace HVO.Protocol;

// Logo of the customer. The size in pixels is stored to know the ratio.
public sealed record PdfLogo(byte[] Content, int Width, int Height)
{
    private const float PointsPerCentimetre = 72f / 2.54f;

    // Fits the logo into the box and keeps its ratio.
    public void Compose(IContainer container, float maxWidthCm, float maxHeightCm)
    {
        var maxWidth = maxWidthCm * PointsPerCentimetre;
        var maxHeight = maxHeightCm * PointsPerCentimetre;
        var scale = Math.Min(maxWidth / Width, maxHeight / Height);

        container
            .Width(Width * scale)
            .Height(Height * scale)
            .Image(Content)
            .FitArea();
    }
}
