using API.Services.Branding;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;

namespace API.Tests.Branding;

public class UnitTestPdfLogoImage
{
    internal static byte[] Png(int width, int height, Rgba32? color = null)
    {
        using var image = new Image<Rgba32>(width, height, color ?? new Rgba32(200, 0, 0, 128));
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return stream.ToArray();
    }

    private static byte[] Jpeg(int width, int height)
    {
        using var image = new Image<Rgba32>(width, height, new Rgba32(0, 0, 200));
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream);
        return stream.ToArray();
    }

    private static byte[] Gif(int width, int height)
    {
        using var image = new Image<Rgba32>(width, height, new Rgba32(0, 200, 0));
        using var stream = new MemoryStream();
        image.SaveAsGif(stream);
        return stream.ToArray();
    }

    [Fact]
    public void Png_WithinLimits_IsKeptAsPngWithSameSize()
    {
        var result = PdfLogoImage.Process(Png(600, 200));

        Assert.True(result.IsValid);
        Assert.Equal((600, 200), (result.Width, result.Height));
        Assert.IsType<PngFormat>(Image.DetectFormat(result.Content!));

        // Still transparent
        using var stored = Image.Load<Rgba32>(result.Content!);
        Assert.Equal(128, stored[0, 0].A);
    }

    [Fact]
    public void Jpeg_IsConvertedToPng()
    {
        var result = PdfLogoImage.Process(Jpeg(300, 300));

        Assert.True(result.IsValid);
        Assert.IsType<PngFormat>(Image.DetectFormat(result.Content!));
    }

    [Theory]
    [InlineData(4000, 1000, 1000, 250)]
    [InlineData(1000, 3000, 333, 1000)]
    public void LargeImage_IsDownscaled_KeepingAspectRatio(int width, int height, int expectedWidth, int expectedHeight)
    {
        var result = PdfLogoImage.Process(Png(width, height));

        Assert.True(result.IsValid);
        Assert.Equal((expectedWidth, expectedHeight), (result.Width, result.Height));
    }

    [Fact]
    public void SmallImage_IsNotUpscaled()
    {
        var result = PdfLogoImage.Process(Png(120, 40));

        Assert.Equal((120, 40), (result.Width, result.Height));
    }

    [Fact]
    public void Gif_IsRejected() =>
        Assert.Equal(PdfLogoImage.UnsupportedFormat, PdfLogoImage.Process(Gif(50, 50)).Error);

    [Fact]
    public void Garbage_IsRejected() =>
        Assert.Equal(PdfLogoImage.UnsupportedFormat, PdfLogoImage.Process("<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray()).Error);

    [Fact]
    public void Empty_IsRejected() =>
        Assert.Equal(PdfLogoImage.EmptyFile, PdfLogoImage.Process([]).Error);

    [Fact]
    public void TooManyBytes_IsRejected() =>
        Assert.Equal(PdfLogoImage.FileTooLarge, PdfLogoImage.Process(new byte[PdfLogoImage.MaxFileBytes + 1]).Error);

    [Fact]
    public void TooManyPixels_IsRejected_WithoutDecoding() =>
        Assert.Equal(PdfLogoImage.DimensionsTooLarge, PdfLogoImage.Process(Png(PdfLogoImage.MaxSourceEdgePixels + 1, 1)).Error);
}
