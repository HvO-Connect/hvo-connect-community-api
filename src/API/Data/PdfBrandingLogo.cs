namespace API.Data;

// Optional logo for all PDFs. There is at most one.
public class PdfBrandingLogo : ITrackable
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;

    // PNG, see PdfLogoImage.
    public byte[] Content { get; set; } = [];

    public int Width { get; set; }
    public int Height { get; set; }
    public Guid? UpdatedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
