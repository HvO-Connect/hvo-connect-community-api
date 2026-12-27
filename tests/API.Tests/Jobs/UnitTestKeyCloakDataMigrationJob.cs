using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using API.Data;
using API.Jobs;
using FS.Keycloak.RestApiClient.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace API.Tests.Jobs;

// Tests which users are marked as removed.
public class UnitTestKeyCloakDataMigrationJob
{
    private static ApplicationDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new ApplicationDbContext(options);
    }

    private static KeyCloakDataMigrationJob CreateJob(ApplicationDbContext db)
    {
        var logger = Substitute.For<ILogger<KeyCloakDataMigrationJob>>();
        var configuration = Substitute.For<IConfiguration>();
        return new KeyCloakDataMigrationJob(logger, db, configuration, null!);
    }

    private static Tuple<UserRepresentation, MappingsRepresentation> KeycloakUser(Guid id)
    {
        return new Tuple<UserRepresentation, MappingsRepresentation>(
            new UserRepresentation { Id = id.ToString(), Username = "user", Email = "user@test.local" },
            new MappingsRepresentation());
    }

    // Another user, so that the list is not empty. An empty list would be ignored.
    private static Tuple<UserRepresentation, MappingsRepresentation> SomeOtherKeycloakUser()
    {
        return KeycloakUser(Guid.NewGuid());
    }

    private static UserEntity SeedUser(
        ApplicationDbContext db,
        Guid id,
        string authProvider,
        bool alreadyFlagged = false)
    {
        var user = new UserEntity
        {
            Id = id,
            AuthProvider = authProvider,
            AuthProviderUserId = id.ToString(),
            Name = "Test User",
            IsNotListedInAuthProviderAnymore = alreadyFlagged,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.UserEntities.Add(user);
        return user;
    }

    [Fact]
    public async Task FlagsLocalKeycloakUser_WhenNoLongerPresentInFreshKeycloakList()
    {
        using var db = CreateInMemoryDb();
        var missingUserId = Guid.NewGuid();
        SeedUser(db, missingUserId, "keycloak");
        await db.SaveChangesAsync();

        var job = CreateJob(db);

        // The list contains other users, but not this one.
        await job.FlagUsersMissingFromKeycloakAsync(
            new List<Tuple<UserRepresentation, MappingsRepresentation>> { SomeOtherKeycloakUser() },
            CancellationToken.None);

        var flagged = await db.UserEntities
            .IgnoreQueryFilters()
            .SingleAsync(x => x.Id == missingUserId);

        Assert.True(flagged.IsNotListedInAuthProviderAnymore);
    }

    [Fact]
    public async Task DoesNotFlagLocalKeycloakUser_WhenStillPresentInFreshKeycloakList()
    {
        using var db = CreateInMemoryDb();
        var stillPresentId = Guid.NewGuid();
        SeedUser(db, stillPresentId, "keycloak");
        await db.SaveChangesAsync();

        var job = CreateJob(db);

        await job.FlagUsersMissingFromKeycloakAsync(
            new List<Tuple<UserRepresentation, MappingsRepresentation>> { KeycloakUser(stillPresentId) },
            CancellationToken.None);

        var user = await db.UserEntities.SingleAsync(x => x.Id == stillPresentId);
        Assert.False(user.IsNotListedInAuthProviderAnymore);
    }

    [Fact]
    public async Task DoesNotTouchUsersOfOtherAuthProviders()
    {
        using var db = CreateInMemoryDb();
        var hiorgUserId = Guid.NewGuid();
        SeedUser(db, hiorgUserId, "hiorg");
        await db.SaveChangesAsync();

        var job = CreateJob(db);

        // HiOrg users must not be changed by the Keycloak job.
        await job.FlagUsersMissingFromKeycloakAsync(
            new List<Tuple<UserRepresentation, MappingsRepresentation>> { SomeOtherKeycloakUser() },
            CancellationToken.None);

        var user = await db.UserEntities.SingleAsync(x => x.Id == hiorgUserId);
        Assert.False(user.IsNotListedInAuthProviderAnymore);
    }

    [Fact]
    public async Task IsIdempotent_WhenUserAlreadyFlagged()
    {
        using var db = CreateInMemoryDb();
        var alreadyFlaggedId = Guid.NewGuid();
        SeedUser(db, alreadyFlaggedId, "keycloak", alreadyFlagged: true);
        await db.SaveChangesAsync();

        var job = CreateJob(db);

        await job.FlagUsersMissingFromKeycloakAsync(
            new List<Tuple<UserRepresentation, MappingsRepresentation>> { SomeOtherKeycloakUser() },
            CancellationToken.None);

        var user = await db.UserEntities
            .IgnoreQueryFilters()
            .SingleAsync(x => x.Id == alreadyFlaggedId);

        Assert.True(user.IsNotListedInAuthProviderAnymore);
    }

    [Fact]
    public async Task FlaggedUser_IsHiddenFromDefaultQuery_ButVisibleWithIgnoreQueryFilters()
    {
        using var db = CreateInMemoryDb();
        var missingUserId = Guid.NewGuid();
        SeedUser(db, missingUserId, "keycloak");
        await db.SaveChangesAsync();

        var job = CreateJob(db);
        await job.FlagUsersMissingFromKeycloakAsync(
            new List<Tuple<UserRepresentation, MappingsRepresentation>> { SomeOtherKeycloakUser() },
            CancellationToken.None);

        var viaDefaultQuery = await db.UserEntities
            .SingleOrDefaultAsync(x => x.Id == missingUserId);
        Assert.Null(viaDefaultQuery);

        var viaIgnoreFilters = await db.UserEntities
            .IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => x.Id == missingUserId);
        Assert.NotNull(viaIgnoreFilters);
    }

    [Fact]
    public async Task DoesNotFlagAnyone_WhenKeycloakListIsEmpty_SafetyGuard()
    {
        using var db = CreateInMemoryDb();
        var wouldBeMissingId = Guid.NewGuid();
        SeedUser(db, wouldBeMissingId, "keycloak");
        await db.SaveChangesAsync();

        var job = CreateJob(db);

        // An empty list is most likely an error, so nobody is marked.
        await job.FlagUsersMissingFromKeycloakAsync(
            new List<Tuple<UserRepresentation, MappingsRepresentation>>(),
            CancellationToken.None);

        var user = await db.UserEntities.SingleAsync(x => x.Id == wouldBeMissingId);
        Assert.False(user.IsNotListedInAuthProviderAnymore);
    }
}
