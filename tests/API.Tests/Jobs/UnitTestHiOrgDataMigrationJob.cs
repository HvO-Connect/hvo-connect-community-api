using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using API.Data;
using API.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace API.Tests.Jobs;

// Tests which users are marked as removed.
public class UnitTestHiOrgDataMigrationJob
{
    private static ApplicationDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new ApplicationDbContext(options);
    }

    private static HiOrgDataMigrationJob CreateJob(ApplicationDbContext db)
    {
        var logger = Substitute.For<ILogger<HiOrgDataMigrationJob>>();
        var configuration = Substitute.For<IConfiguration>();
        var httpClientFactory = Substitute.For<IHttpClientFactory>();
        return new HiOrgDataMigrationJob(logger, db, configuration, httpClientFactory);
    }

    private static HiOrgDataMigrationJob.HiOrgUserRecord HiOrgUser(string providerId)
    {
        return new HiOrgDataMigrationJob.HiOrgUserRecord(
            providerId,
            "Vorname",
            "Nachname",
            "user@test.local",
            "Vorname Nachname",
            new List<string>(),
            new List<string>());
    }

    // Another user, so that the list is not empty. An empty list would be ignored.
    private static HiOrgDataMigrationJob.HiOrgUserRecord SomeOtherHiOrgUser()
    {
        return HiOrgUser("hiorg-someone-else-" + Guid.NewGuid());
    }

    private static UserEntity SeedUser(
        ApplicationDbContext db,
        Guid id,
        string authProviderUserId,
        string authProvider,
        bool alreadyFlagged = false)
    {
        var user = new UserEntity
        {
            Id = id,
            AuthProvider = authProvider,
            AuthProviderUserId = authProviderUserId,
            Name = "Test User",
            IsNotListedInAuthProviderAnymore = alreadyFlagged,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.UserEntities.Add(user);
        return user;
    }

    [Fact]
    public async Task FlagsLocalHiOrgUser_WhenNoLongerPresentInFreshHiOrgList()
    {
        using var db = CreateInMemoryDb();
        var missingUserId = Guid.NewGuid();
        SeedUser(db, missingUserId, "hiorg-missing", "hiorg");
        await db.SaveChangesAsync();

        var job = CreateJob(db);

        // The list contains other users, but not this one.
        await job.FlagUsersMissingFromHiOrgAsync(
            new List<HiOrgDataMigrationJob.HiOrgUserRecord> { SomeOtherHiOrgUser() },
            "hiorg",
            CancellationToken.None);

        var flagged = await db.UserEntities
            .IgnoreQueryFilters()
            .SingleAsync(x => x.Id == missingUserId);

        Assert.True(flagged.IsNotListedInAuthProviderAnymore);
    }

    [Fact]
    public async Task DeletesWebStorageKey_OnlyOfFlaggedUser()
    {
        using var db = CreateInMemoryDb();
        var missingUserId = Guid.NewGuid();
        var stillPresentId = Guid.NewGuid();
        SeedUser(db, missingUserId, "hiorg-missing", "hiorg");
        SeedUser(db, stillPresentId, "hiorg-still-here", "hiorg");
        db.WebStorageKeys.Add(new WebStorageKey { UserId = missingUserId, EncryptedKey = new byte[60] });
        db.WebStorageKeys.Add(new WebStorageKey { UserId = stillPresentId, EncryptedKey = new byte[60] });
        await db.SaveChangesAsync();

        var job = CreateJob(db);

        await job.FlagUsersMissingFromHiOrgAsync(
            new List<HiOrgDataMigrationJob.HiOrgUserRecord> { HiOrgUser("hiorg-still-here") },
            "hiorg",
            CancellationToken.None);

        var remaining = await db.WebStorageKeys.SingleAsync();
        Assert.Equal(stillPresentId, remaining.UserId);
    }

    [Fact]
    public async Task DoesNotFlagLocalHiOrgUser_WhenStillPresentInFreshHiOrgList()
    {
        using var db = CreateInMemoryDb();
        var stillPresentId = Guid.NewGuid();
        SeedUser(db, stillPresentId, "hiorg-still-here", "hiorg");
        await db.SaveChangesAsync();

        var job = CreateJob(db);

        await job.FlagUsersMissingFromHiOrgAsync(
            new List<HiOrgDataMigrationJob.HiOrgUserRecord> { HiOrgUser("hiorg-still-here") },
            "hiorg",
            CancellationToken.None);

        var user = await db.UserEntities.SingleAsync(x => x.Id == stillPresentId);
        Assert.False(user.IsNotListedInAuthProviderAnymore);
    }

    [Fact]
    public async Task DoesNotTouchUsersOfOtherAuthProviders()
    {
        using var db = CreateInMemoryDb();
        var keycloakUserId = Guid.NewGuid();
        SeedUser(db, keycloakUserId, keycloakUserId.ToString(), "keycloak");
        await db.SaveChangesAsync();

        var job = CreateJob(db);

        // Keycloak users must not be changed by the HiOrg job.
        await job.FlagUsersMissingFromHiOrgAsync(
            new List<HiOrgDataMigrationJob.HiOrgUserRecord> { SomeOtherHiOrgUser() },
            "hiorg",
            CancellationToken.None);

        var user = await db.UserEntities.SingleAsync(x => x.Id == keycloakUserId);
        Assert.False(user.IsNotListedInAuthProviderAnymore);
    }

    [Fact]
    public async Task IsIdempotent_WhenUserAlreadyFlagged()
    {
        using var db = CreateInMemoryDb();
        var alreadyFlaggedId = Guid.NewGuid();
        SeedUser(db, alreadyFlaggedId, "hiorg-already-flagged", "hiorg", alreadyFlagged: true);
        await db.SaveChangesAsync();

        var job = CreateJob(db);

        await job.FlagUsersMissingFromHiOrgAsync(
            new List<HiOrgDataMigrationJob.HiOrgUserRecord> { SomeOtherHiOrgUser() },
            "hiorg",
            CancellationToken.None);

        var user = await db.UserEntities
            .IgnoreQueryFilters()
            .SingleAsync(x => x.Id == alreadyFlaggedId);

        Assert.True(user.IsNotListedInAuthProviderAnymore);
    }

    [Fact]
    public async Task DoesNotFlagAnyone_WhenHiOrgListIsEmpty_SafetyGuard()
    {
        using var db = CreateInMemoryDb();
        var wouldBeMissingId = Guid.NewGuid();
        SeedUser(db, wouldBeMissingId, "hiorg-would-be-missing", "hiorg");
        await db.SaveChangesAsync();

        var job = CreateJob(db);

        // An empty list is most likely an error, so nobody is marked.
        await job.FlagUsersMissingFromHiOrgAsync(
            new List<HiOrgDataMigrationJob.HiOrgUserRecord>(),
            "hiorg",
            CancellationToken.None);

        var user = await db.UserEntities.SingleAsync(x => x.Id == wouldBeMissingId);
        Assert.False(user.IsNotListedInAuthProviderAnymore);
    }
}
