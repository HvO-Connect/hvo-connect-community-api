using API.Data;
using HVO.Protocol;
using Microsoft.EntityFrameworkCore;

namespace API.Services.Branding;

public static class PdfLogoQueries
{
    // Null if no logo was uploaded.
    public static Task<PdfLogo?> GetPdfLogoAsync(this ApplicationDbContext dbContext, CancellationToken cancellationToken) =>
        dbContext.PdfBrandingLogos.AsNoTracking()
            .Where(l => l.Id == PdfBrandingLogo.SingletonId)
            .Select(l => new PdfLogo(l.Content, l.Width, l.Height))
            .FirstOrDefaultAsync(cancellationToken);
}
