using API.Controllers.CsvExport.Resolver;
using API.Data;
using HVO.Domain.Data;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using OpenSearch.Client;
using Xunit;

namespace API.Tests.CsvExportTests;

// The export always uses whole days, no matter which time is sent.
public class DateRangeNormalizationTests
{
    [Fact]
    public void NormalizeToFullDays_TruncatesStartTimeToMidnight_RegardlessOfTimeOfDay()
    {
        var start = new DateTimeOffset(2026, 7, 1, 21, 30, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2026, 7, 1, 21, 30, 0, TimeSpan.Zero);

        var (normalizedStart, _) = ProtocolResolver.NormalizeToFullDays(start, end);

        Assert.Equal(
            new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero),
            normalizedStart);
    }

    [Fact]
    public void NormalizeToFullDays_ExtendsEndTimeToLastPossibleMomentOfDay()
    {
        var start = new DateTimeOffset(2026, 7, 1, 5, 0, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2026, 7, 1, 5, 0, 0, TimeSpan.Zero);

        var (_, normalizedEnd) = ProtocolResolver.NormalizeToFullDays(start, end);

        var expectedEnd = new DateTimeOffset(2026, 7, 2, 0, 0, 0, TimeSpan.Zero)
            .AddTicks(-1);

        Assert.Equal(expectedEnd, normalizedEnd);
        Assert.Equal(23, normalizedEnd.Hour);
        Assert.Equal(59, normalizedEnd.Minute);
        Assert.Equal(59, normalizedEnd.Second);
    }

    [Fact]
    public void NormalizeToFullDays_PreservesOffset_AvoidingUtcConversionDayShift()
    {
        // In UTC this would be June 30, but the day must be July 1.
        var offset = TimeSpan.FromHours(2);
        var start = new DateTimeOffset(2026, 7, 1, 0, 0, 0, offset);
        var end = new DateTimeOffset(2026, 7, 1, 0, 0, 0, offset);

        var (normalizedStart, normalizedEnd) = ProtocolResolver.NormalizeToFullDays(start, end);

        Assert.Equal(new DateTimeOffset(2026, 7, 1, 0, 0, 0, offset), normalizedStart);
        Assert.Equal(
            new DateTimeOffset(2026, 7, 2, 0, 0, 0, offset).AddTicks(-1),
            normalizedEnd);
    }

    [Fact]
    public void NormalizeToFullDays_HandlesStartAndEndOnSameDay_WithReversedTimeOfDay()
    {
        // The start time is later than the end time, but both are on the same day.
        var start = new DateTimeOffset(2026, 7, 1, 23, 0, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2026, 7, 1, 1, 0, 0, TimeSpan.Zero);

        var (normalizedStart, normalizedEnd) = ProtocolResolver.NormalizeToFullDays(start, end);

        Assert.True(normalizedStart < normalizedEnd);
        Assert.Equal(new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero), normalizedStart);
    }

    [Fact]
    public async Task ResolveAsync_DoesNotThrow_WhenStartAndEndAreSameDayWithReversedTimeOfDay()
    {
        // This range was rejected in the past.
        using var db = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);

        var user = new API.Data.UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "u1",
            Name = "Test User",
            OwnedGroups = new List<API.Data.Group>(),
            AppRoles = Array.Empty<API.Data.ApplicationRole>(),
            GroupRoles = new List<API.Data.GroupRole>()
        };
        db.UserEntities.Add(user);
        db.SaveChanges();

        var osClient = Substitute.For<IOpenSearchClient>();
        CsvExportFixtures.SetupTemplateNameLookup(osClient, "tpl-1", "Test Vorlage");

        var resolver = new ProtocolResolver(osClient, db);

        var start = new DateTimeOffset(2026, 7, 1, 23, 0, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2026, 7, 1, 1, 0, 0, TimeSpan.Zero);

        // The missing right is expected here, not an error about the range.
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            resolver.ResolveAsync(
                user,
                "tpl-1",
                start,
                end,
                onlyOwnGroup: false,
                CancellationToken.None));
    }
}
