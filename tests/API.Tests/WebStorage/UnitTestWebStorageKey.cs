using System.Security.Claims;
using System.Security.Cryptography;
using API.Controllers;
using API.Data;
using API.Services.WebStorage;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace API.Tests.WebStorage;

public class UnitTestWebStorageKey
{
    private static readonly string MasterKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private static ApplicationDbContext CreateInMemoryDb() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static WebStorageKeyService CreateService(ApplicationDbContext db, string? masterKey = null) =>
        new(db, Options.Create(new WebStorageKeyOptions { MasterKey = masterKey ?? MasterKey }));

    private static UserEntity SeedUser(ApplicationDbContext db)
    {
        var user = new UserEntity
        {
            Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = $"user-{Guid.NewGuid()}", Name = "User",
            OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>()
        };
        db.UserEntities.Add(user);
        db.SaveChanges();
        return user;
    }

    private static WebStorageKeyController CreateController(ApplicationDbContext db, Guid userId, bool e2ee = true,
        string? masterKey = null)
    {
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "TestAuth"))
        };
        if (e2ee)
        {
            // Set by EncryptedRequestFilter if the request asks for encryption.
            http.Items["E2EE_SenderInfo"] = (userId, 1);
        }

        return new WebStorageKeyController(CreateService(db, masterKey), db, NullLogger<WebStorageKeyController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = http }
        };
    }

    [Fact]
    public async Task SameUser_GetsTheSameKeyEveryTime()
    {
        using var db = CreateInMemoryDb();
        var user = SeedUser(db);

        var first = await CreateService(db).GetOrCreateAsync(user.Id, CancellationToken.None);
        var second = await CreateService(db).GetOrCreateAsync(user.Id, CancellationToken.None);

        Assert.Equal(32, first.Key.Length);
        Assert.Equal(1, first.KeyId);
        Assert.Equal(first.Key, second.Key);
        Assert.Single(db.WebStorageKeys);
    }

    [Fact]
    public async Task DifferentUsers_GetDifferentKeys()
    {
        using var db = CreateInMemoryDb();
        var service = CreateService(db);

        var a = await service.GetOrCreateAsync(SeedUser(db).Id, CancellationToken.None);
        var b = await service.GetOrCreateAsync(SeedUser(db).Id, CancellationToken.None);

        Assert.NotEqual(a.Key, b.Key);
    }

    [Fact]
    public async Task Database_HoldsOnlyCiphertext()
    {
        using var db = CreateInMemoryDb();
        var user = SeedUser(db);

        var material = await CreateService(db).GetOrCreateAsync(user.Id, CancellationToken.None);

        var stored = (await db.WebStorageKeys.SingleAsync()).EncryptedKey;
        Assert.Equal(12 + 16 + 32, stored.Length);
        Assert.False(stored.AsSpan().IndexOf(material.Key) >= 0);
    }

    [Fact]
    public async Task WrongMasterKey_CannotDecrypt()
    {
        using var db = CreateInMemoryDb();
        var user = SeedUser(db);
        await CreateService(db).GetOrCreateAsync(user.Id, CancellationToken.None);

        var otherMasterKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await Assert.ThrowsAnyAsync<CryptographicException>(() =>
            CreateService(db, otherMasterKey).GetOrCreateAsync(user.Id, CancellationToken.None));
    }

    [Fact]
    public async Task RowMovedToAnotherUser_CannotDecrypt()
    {
        using var db = CreateInMemoryDb();
        var victim = SeedUser(db);
        var attacker = SeedUser(db);
        await CreateService(db).GetOrCreateAsync(victim.Id, CancellationToken.None);

        var row = await db.WebStorageKeys.SingleAsync();
        db.WebStorageKeys.Remove(row);
        db.WebStorageKeys.Add(new WebStorageKey { UserId = attacker.Id, KeyId = row.KeyId, EncryptedKey = row.EncryptedKey });
        await db.SaveChangesAsync();

        await Assert.ThrowsAnyAsync<CryptographicException>(() =>
            CreateService(db).GetOrCreateAsync(attacker.Id, CancellationToken.None));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not base64!")]
    [InlineData("AAAA")]
    public void InvalidOrMissingMasterKey_IsRejected(string masterKey)
    {
        Assert.False(new WebStorageKeyOptions { MasterKey = masterKey }.TryGetMasterKey(out _));
    }

    [Fact]
    public async Task Endpoint_ReturnsKeyAsBase64()
    {
        using var db = CreateInMemoryDb();
        var user = SeedUser(db);

        var result = await CreateController(db, user.Id).GetWebStorageKey();

        var response = Assert.IsType<WebStorageKeyResponse>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal("1", response.KeyId);
        Assert.Equal(32, Convert.FromBase64String(response.Key).Length);
    }

    [Fact]
    public async Task Endpoint_WithoutE2ee_IsRejected_AndCreatesNoKey()
    {
        using var db = CreateInMemoryDb();
        var user = SeedUser(db);

        var result = await CreateController(db, user.Id, e2ee: false).GetWebStorageKey();

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Empty(db.WebStorageKeys);
    }

    [Fact]
    public async Task Endpoint_UnknownOrRemovedUser_IsUnauthorized()
    {
        using var db = CreateInMemoryDb();
        var removed = SeedUser(db);
        removed.IsNotListedInAuthProviderAnymore = true;
        await db.SaveChangesAsync();

        Assert.IsType<UnauthorizedResult>((await CreateController(db, Guid.NewGuid()).GetWebStorageKey()).Result);
        Assert.IsType<UnauthorizedResult>((await CreateController(db, removed.Id).GetWebStorageKey()).Result);
    }

    [Fact]
    public async Task Endpoint_WithoutMasterKey_Returns503()
    {
        using var db = CreateInMemoryDb();
        var user = SeedUser(db);

        var result = await CreateController(db, user.Id, masterKey: "").GetWebStorageKey();

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, Assert.IsType<StatusCodeResult>(result.Result).StatusCode);
    }

    [Fact]
    public void Endpoint_IsNotCacheable()
    {
        var attribute = typeof(WebStorageKeyController).GetMethod(nameof(WebStorageKeyController.GetWebStorageKey))!
            .GetCustomAttributes(typeof(ResponseCacheAttribute), false).Cast<ResponseCacheAttribute>().Single();
        Assert.True(attribute.NoStore);
    }
}
