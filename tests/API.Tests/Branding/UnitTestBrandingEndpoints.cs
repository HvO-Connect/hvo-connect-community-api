using System.Security.Claims;
using API.Controllers;
using API.Controllers.ResponseTypes;
using API.Data;
using API.Services.Branding;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace API.Tests.Branding;

public class UnitTestBrandingEndpoints
{
    private static ApplicationDbContext CreateInMemoryDb() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static (BrandingController Controller, UserEntity Admin) CreateController(ApplicationDbContext db)
    {
        var admin = new UserEntity
        {
            Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = $"admin-{Guid.NewGuid()}", Name = "Admin",
            OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>()
        };
        db.UserEntities.Add(admin);
        db.SaveChanges();

        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, admin.Id.ToString())], "TestAuth"))
        };
        var controller = new BrandingController(NullLogger<BrandingController>.Instance, db)
        {
            ControllerContext = new ControllerContext { HttpContext = http }
        };
        return (controller, admin);
    }

    private static IFormFile File(byte[] bytes, string name = "logo.png") =>
        new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", name);

    [Fact]
    public async Task WithoutUpload_ThereIsNoLogo()
    {
        using var db = CreateInMemoryDb();
        var (controller, _) = CreateController(db);

        Assert.IsType<NotFoundResult>(await controller.GetPdfLogo());
        Assert.Null(await db.GetPdfLogoAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Upload_StoresLogo_AndReplacesThePreviousOne()
    {
        using var db = CreateInMemoryDb();
        var (controller, admin) = CreateController(db);

        Assert.IsType<OkObjectResult>((await controller.UploadPdfLogo(File(UnitTestPdfLogoImage.Png(300, 100)))).Result);
        var second = Assert.IsType<PdfLogoResponse>(Assert.IsType<OkObjectResult>(
            (await controller.UploadPdfLogo(File(UnitTestPdfLogoImage.Png(200, 200)))).Result).Value);

        Assert.Equal((200, 200), (second.Width, second.Height));
        var stored = await db.PdfBrandingLogos.SingleAsync();
        Assert.Equal(admin.Id, stored.UpdatedByUserId);

        var file = Assert.IsType<FileContentResult>(await controller.GetPdfLogo());
        Assert.Equal("image/png", file.ContentType);
        Assert.Equal(stored.Content, file.FileContents);

        var logo = await db.GetPdfLogoAsync(CancellationToken.None);
        Assert.Equal((200, 200), (logo!.Width, logo.Height));
    }

    [Fact]
    public async Task InvalidUpload_KeepsTheCurrentLogo()
    {
        using var db = CreateInMemoryDb();
        var (controller, _) = CreateController(db);
        await controller.UploadPdfLogo(File(UnitTestPdfLogoImage.Png(300, 100)));

        var result = await controller.UploadPdfLogo(File("not an image"u8.ToArray()));

        var error = Assert.IsType<PdfLogoUploadErrorResponse>(Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Equal(PdfLogoImage.UnsupportedFormat, error.Code);
        Assert.Equal(300, (await db.PdfBrandingLogos.SingleAsync()).Width);
    }

    [Fact]
    public async Task MissingFile_IsRejected()
    {
        using var db = CreateInMemoryDb();
        var (controller, _) = CreateController(db);

        var result = await controller.UploadPdfLogo(null);

        var error = Assert.IsType<PdfLogoUploadErrorResponse>(Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Equal(PdfLogoImage.EmptyFile, error.Code);
    }

    [Fact]
    public async Task Delete_RemovesLogo_AndIsIdempotent()
    {
        using var db = CreateInMemoryDb();
        var (controller, _) = CreateController(db);
        await controller.UploadPdfLogo(File(UnitTestPdfLogoImage.Png(300, 100)));

        Assert.IsType<NoContentResult>(await controller.DeletePdfLogo());
        Assert.IsType<NoContentResult>(await controller.DeletePdfLogo());

        Assert.Empty(await db.PdfBrandingLogos.ToListAsync());
        Assert.IsType<NotFoundResult>(await controller.GetPdfLogo());
    }
}
