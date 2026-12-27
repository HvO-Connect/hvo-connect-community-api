using API.Authorization;
using API.Controllers.ResponseTypes;
using API.Data;
using API.Services.Branding;
using Asp.Versioning;
using HVO.Domain.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace API.Controllers;

// Logo at the top right of all PDFs. Without a logo the PDFs stay unchanged.
[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/branding")]
public class BrandingController : ControllerBase
{
    private const string PngContentType = "image/png";

    private readonly ILogger<BrandingController> _logger;
    private readonly ApplicationDbContext _dbContext;

    public BrandingController(ILogger<BrandingController> logger, ApplicationDbContext dbContext)
    {
        _logger = logger;
        _dbContext = dbContext;
    }

    [HttpGet, Route("pdf-logo"), Authorize, PermissionRequirement(PermissionIdentifiers.ManageBranding)]
    public async Task<IActionResult> GetPdfLogo()
    {
        var logo = await _dbContext.PdfBrandingLogos.FindAsync([PdfBrandingLogo.SingletonId], HttpContext.RequestAborted);
        return logo is null ? NotFound() : File(logo.Content, PngContentType, "pdf-logo.png");
    }

    [HttpPut, Route("pdf-logo"), Authorize, PermissionRequirement(PermissionIdentifiers.ManageBranding)]
    [RequestSizeLimit(PdfLogoImage.MaxFileBytes + 64 * 1024)] // Plus the overhead of the upload format
    [RequestFormLimits(MultipartBodyLengthLimit = PdfLogoImage.MaxFileBytes + 64 * 1024)]
    public async Task<ActionResult<PdfLogoResponse>> UploadPdfLogo(IFormFile? file)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new PdfLogoUploadErrorResponse(PdfLogoImage.EmptyFile));
        if (file.Length > PdfLogoImage.MaxFileBytes)
            return BadRequest(new PdfLogoUploadErrorResponse(PdfLogoImage.FileTooLarge, PdfLogoImage.MaxFileBytes));

        byte[] content;
        await using (var stream = file.OpenReadStream())
        using (var buffer = new MemoryStream((int)file.Length))
        {
            await stream.CopyToAsync(buffer, HttpContext.RequestAborted);
            content = buffer.ToArray();
        }

        var result = PdfLogoImage.Process(content);
        if (!result.IsValid)
        {
            int? limit = result.Error switch
            {
                PdfLogoImage.FileTooLarge => PdfLogoImage.MaxFileBytes,
                PdfLogoImage.DimensionsTooLarge => PdfLogoImage.MaxSourceEdgePixels,
                _ => null
            };
            return BadRequest(new PdfLogoUploadErrorResponse(result.Error!, limit));
        }

        var userResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        var userId = userResult.IsSuccessful ? userResult.Value.Id : (Guid?)null;

        var logo = await _dbContext.PdfBrandingLogos.FindAsync([PdfBrandingLogo.SingletonId], HttpContext.RequestAborted);
        if (logo is null)
        {
            logo = new PdfBrandingLogo();
            _dbContext.PdfBrandingLogos.Add(logo);
        }

        logo.Content = result.Content!;
        logo.Width = result.Width;
        logo.Height = result.Height;
        logo.UpdatedByUserId = userId;

        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);
        _logger.LogInformation("PDF logo replaced by {UserId}: {Width}x{Height}px, {Bytes} bytes", userId, logo.Width, logo.Height, logo.Content.Length);

        return Ok(new PdfLogoResponse(logo.Width, logo.Height, logo.Content.Length, logo.UpdatedAt));
    }

    // Deletes the logo. New PDFs are created without a logo.
    [HttpDelete, Route("pdf-logo"), Authorize, PermissionRequirement(PermissionIdentifiers.ManageBranding)]
    public async Task<IActionResult> DeletePdfLogo()
    {
        var logo = await _dbContext.PdfBrandingLogos.FindAsync([PdfBrandingLogo.SingletonId], HttpContext.RequestAborted);
        if (logo is not null)
        {
            _dbContext.PdfBrandingLogos.Remove(logo);
            await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);
            _logger.LogInformation("PDF logo removed");
        }

        return NoContent();
    }
}
