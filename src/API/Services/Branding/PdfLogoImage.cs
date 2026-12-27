using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace API.Services.Branding;

// Accepts PNG and JPEG, checked by content. The logo is rotated, made smaller, saved as PNG and its metadata is
// removed.
public static class PdfLogoImage
{
    public const int MaxFileBytes = 2 * 1024 * 1024;

    // Larger images are not decoded, because they could use too much memory.
    public const int MaxSourceEdgePixels = 8000;

    // Enough for 300 dpi in the widest logo box
    public const int MaxStoredEdgePixels = 1000;

    public const string EmptyFile = "empty_file";
    public const string FileTooLarge = "file_too_large";
    public const string UnsupportedFormat = "unsupported_format";
    public const string DimensionsTooLarge = "dimensions_too_large";

    public static PdfLogoImageResult Process(byte[] content)
    {
        if (content.Length == 0)
            return PdfLogoImageResult.Fail(EmptyFile);
        if (content.Length > MaxFileBytes)
            return PdfLogoImageResult.Fail(FileTooLarge);

        IImageFormat format;
        ImageInfo info;
        try
        {
            format = Image.DetectFormat(content);
            info = Image.Identify(content);
        }
        catch (Exception e) when (e is UnknownImageFormatException or InvalidImageContentException or NotSupportedException)
        {
            return PdfLogoImageResult.Fail(UnsupportedFormat);
        }

        if (format is not (PngFormat or JpegFormat))
            return PdfLogoImageResult.Fail(UnsupportedFormat);
        if (info.Width > MaxSourceEdgePixels || info.Height > MaxSourceEdgePixels)
            return PdfLogoImageResult.Fail(DimensionsTooLarge);

        try
        {
            using var image = Image.Load<Rgba32>(content);

            // Only the first image of an animated PNG
            while (image.Frames.Count > 1)
                image.Frames.RemoveFrame(1);

            image.Mutate(x => x.AutoOrient());
            if (image.Width > MaxStoredEdgePixels || image.Height > MaxStoredEdgePixels)
            {
                image.Mutate(x => x.Resize(new ResizeOptions
                {
                    Mode = ResizeMode.Max,
                    Size = new Size(MaxStoredEdgePixels, MaxStoredEdgePixels)
                }));
            }

            image.Metadata.ExifProfile = null;
            image.Metadata.XmpProfile = null;

            using var output = new MemoryStream();
            image.SaveAsPng(output);
            return PdfLogoImageResult.Ok(output.ToArray(), image.Width, image.Height);
        }
        catch (Exception e) when (e is InvalidImageContentException or NotSupportedException)
        {
            return PdfLogoImageResult.Fail(UnsupportedFormat);
        }
    }
}

public sealed record PdfLogoImageResult(byte[]? Content, int Width, int Height, string? Error)
{
    public bool IsValid => Error is null;

    public static PdfLogoImageResult Ok(byte[] content, int width, int height) => new(content, width, height, null);

    public static PdfLogoImageResult Fail(string error) => new(null, 0, 0, error);
}
