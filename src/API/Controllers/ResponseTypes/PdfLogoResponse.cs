namespace API.Controllers.ResponseTypes;

public sealed record PdfLogoResponse(int Width, int Height, int SizeBytes, DateTimeOffset UpdatedAt);

// Codes are in PdfLogoImage. Limit is the exceeded limit in bytes or pixels.
public sealed record PdfLogoUploadErrorResponse(string Code, int? Limit = null);
