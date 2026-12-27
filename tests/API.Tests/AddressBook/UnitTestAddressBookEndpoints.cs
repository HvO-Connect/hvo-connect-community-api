using System.Security.Claims;
using System.Text;
using API.Controllers;
using API.Controllers.ResponseTypes;
using API.Data;
using API.Services.AddressBook;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace API.Tests.AddressBook;

public class UnitTestAddressBookEndpoints
{
    private const string Header = "Name;Category;Street;HouseNumber;ZipCode;City;Country";

    private static ApplicationDbContext CreateInMemoryDb() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static (AddressBookController Controller, UserEntity Admin) CreateController(ApplicationDbContext db)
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
        var controller = new AddressBookController(NullLogger<AddressBookController>.Instance, db)
        {
            ControllerContext = new ControllerContext { HttpContext = http }
        };
        return (controller, admin);
    }

    private static IFormFile Csv(params string[] rows)
    {
        var bytes = Encoding.UTF8.GetBytes(string.Join("\r\n", [Header, .. rows]));
        return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "addresses.csv");
    }

    private static T OkValue<T>(ActionResult<T> result) => Assert.IsType<T>(Assert.IsType<OkObjectResult>(result.Result).Value);

    [Fact]
    public async Task Version_BeforeAnyImport_MatchesTheEmptyBook()
    {
        using var db = CreateInMemoryDb();
        var (controller, _) = CreateController(db);

        var version = OkValue(await controller.GetVersion()).Version;
        var book = OkValue(await controller.GetAddressBook());

        Assert.Matches("^[0-9a-f]{64}$", version);
        Assert.Equal(version, book.Version);
        Assert.Empty(book.Entries);
    }

    [Fact]
    public async Task Import_ReplacesTheWholeBook_AndChangesTheVersion()
    {
        using var db = CreateInMemoryDb();
        var (controller, admin) = CreateController(db);
        var emptyVersion = OkValue(await controller.GetVersion()).Version;

        var first = OkValue(await controller.Import(Csv("Alt;;Weg;1;12345;Stadt;", "Auch alt;;Weg;2;12345;Stadt;")));
        var second = OkValue(await controller.Import(Csv("Klinikum;Krankenhaus;Musterstraße;1;12345;Musterstadt;Deutschland",
            "Sportplatz;;Am Sportpark;3;12345;Musterstadt;")));

        Assert.True(first.Changed);
        Assert.True(second.Changed);
        Assert.Equal(2, second.Count);
        Assert.NotEqual(emptyVersion, first.Version);
        Assert.NotEqual(first.Version, second.Version);

        var book = OkValue(await controller.GetAddressBook());
        Assert.Equal(second.Version, book.Version);
        Assert.Equal(second.Version, OkValue(await controller.GetVersion()).Version);
        Assert.Equal(new[] { "Klinikum", "Sportplatz" }, book.Entries.Select(e => e.Name));
        Assert.Null(book.Entries[1].Category);

        var state = await db.AddressBookStates.SingleAsync();
        Assert.Equal(admin.Id, state.UpdatedByUserId);
    }

    [Fact]
    public async Task Import_SameContentAgain_DoesNotChangeAnything()
    {
        using var db = CreateInMemoryDb();
        var (controller, _) = CreateController(db);

        var first = OkValue(await controller.Import(Csv("Klinikum;;Weg;1;12345;Stadt;")));
        var idsBefore = await db.AddressBookEntries.Select(e => e.Id).ToListAsync();

        // Same content with a different format, so the version stays the same.
        var bytes = Encoding.UTF8.GetBytes("Name,Street,HouseNumber,ZipCode,City\r\n Klinikum ,Weg,1,12345,Stadt");
        var again = OkValue(await controller.Import(new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "a.csv")));

        Assert.False(again.Changed);
        Assert.Equal(first.Version, again.Version);
        Assert.Equal(idsBefore, await db.AddressBookEntries.Select(e => e.Id).ToListAsync());
    }

    [Fact]
    public async Task Import_InvalidFile_KeepsTheCurrentBook()
    {
        using var db = CreateInMemoryDb();
        var (controller, _) = CreateController(db);
        var current = OkValue(await controller.Import(Csv("Klinikum;;Weg;1;12345;Stadt;")));

        var result = await controller.Import(Csv("Neu;;Weg;1;12345;Stadt;", ";;Weg;1;12345;Stadt;"));

        var badRequest = Assert.IsType<BadRequestObjectResult>(result.Result);
        var errors = Assert.IsType<AddressBookImportErrorResponse>(badRequest.Value).Errors;
        Assert.Equal(AddressBookImportError.Required, Assert.Single(errors).Code);

        Assert.Equal(current.Version, OkValue(await controller.GetVersion()).Version);
        Assert.Equal("Klinikum", (await db.AddressBookEntries.SingleAsync()).Name);
    }

    [Fact]
    public async Task Import_MissingOrEmptyFile_IsRejected()
    {
        using var db = CreateInMemoryDb();
        var (controller, _) = CreateController(db);

        foreach (var file in new IFormFile?[] { null, new FormFile(new MemoryStream(), 0, 0, "file", "empty.csv") })
        {
            var badRequest = Assert.IsType<BadRequestObjectResult>((await controller.Import(file)).Result);
            Assert.Equal(AddressBookImportError.EmptyFile, Assert.Single(Assert.IsType<AddressBookImportErrorResponse>(badRequest.Value).Errors).Code);
        }
    }

    [Fact]
    public async Task Import_HeaderOnly_EmptiesTheBook()
    {
        using var db = CreateInMemoryDb();
        var (controller, _) = CreateController(db);
        var emptyVersion = OkValue(await controller.GetVersion()).Version;
        await controller.Import(Csv("Klinikum;;Weg;1;12345;Stadt;"));

        var cleared = OkValue(await controller.Import(Csv()));

        Assert.True(cleared.Changed);
        Assert.Equal(0, cleared.Count);
        Assert.Equal(emptyVersion, cleared.Version);
        Assert.Empty(db.AddressBookEntries);
    }

    [Fact]
    public async Task Export_ReturnsTheCurrentBookInUploadFormat()
    {
        using var db = CreateInMemoryDb();
        var (controller, _) = CreateController(db);
        await controller.Import(Csv("\"Sportplatz \"\"Grüne Wiese\"\"\";;Am Sportpark;3;12345;Musterstadt;",
            "Klinikum;Krankenhaus;Musterstraße;1;12345;Musterstadt;Deutschland"));
        var version = OkValue(await controller.GetVersion()).Version;

        var file = await controller.Export();

        Assert.Equal("address-book.csv", file.FileDownloadName);
        Assert.StartsWith("text/csv", file.ContentType, StringComparison.Ordinal);

        var reimport = OkValue(await controller.Import(new FormFile(new MemoryStream(file.FileContents), 0, file.FileContents.Length, "file", "a.csv")));
        Assert.False(reimport.Changed);
        Assert.Equal(version, reimport.Version);
    }

    [Fact]
    public async Task Export_WithoutBook_IsTheEmptyTemplate()
    {
        using var db = CreateInMemoryDb();
        var (controller, _) = CreateController(db);

        var file = await controller.Export();

        Assert.Equal(Header + "\r\n", Encoding.UTF8.GetString(file.FileContents, 3, file.FileContents.Length - 3));
    }
}
