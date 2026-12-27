using System.Security.Cryptography;
using API.Data;
using API.Services.Sharing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace API.Tests.Sharing;

public class ProtocolShareServiceTests
{
    private static readonly byte[] Pdf = System.Text.Encoding.ASCII.GetBytes("%PDF-1.7 fake protocol content");
    private static readonly Guid Actor = Guid.NewGuid();

    private static async Task<CreatedShare> CreateAsync(ShareTestEnvironment env, string protocolId = "proto-1")
    {
        var result = await env.Service.CreateAsync(protocolId, Actor, Pdf, CancellationToken.None);
        Assert.Equal(CreateShareStatus.Created, result.Status);
        return result.Share!;
    }

    [Fact]
    public async Task Create_ReturnsKennungCodeAndLink_AndStoresOnlyCiphertext()
    {
        var env = new ShareTestEnvironment();

        var share = await CreateAsync(env);

        Assert.Matches("^[2-9A-HJ-NP-Z]{6}$", share.ShortId);
        Assert.Equal($"K4T-{share.ShortId}", share.Kennung);
        Assert.Equal($"https://share.example.test/s/K4T-{share.ShortId}", share.Link);
        Assert.Equal(10, share.Code.Length);
        Assert.Equal(env.Time.GetUtcNow().AddMinutes(120), share.ExpiresAt);
        Assert.Equal(2, share.MaxDownloads);

        var stored = Assert.Single(env.Store.Objects);
        Assert.Equal($"shares/{share.ShortId}.bin", stored.Key);
        Assert.False(stored.Value.AsSpan().IndexOf(Pdf) >= 0, "the stored object must not contain the plaintext");
    }

    [Fact]
    public async Task Create_DoesNotPersistTheCodeOrKey()
    {
        var env = new ShareTestEnvironment();
        var share = await CreateAsync(env);

        var row = await env.Db.ProtocolShares.SingleAsync();
        var key = await env.KeyFor(share.ShortId, share.Code);
        var verifier = Convert.FromBase64String(await env.VerifierFor(share.ShortId, share.Code));

        Assert.DoesNotContain(share.Code, row.ObjectKey + row.ShortId + row.ProtocolId);
        Assert.NotEqual(verifier, row.VerifierHash); // Only a hash is stored
        Assert.NotEqual(key, row.VerifierHash);
        Assert.Equal(ProtocolShareCrypto.HashVerifier(verifier), row.VerifierHash);
    }

    [Fact]
    public async Task Download_WithCorrectCode_ReturnsCiphertextThatDecryptsToThePdf()
    {
        var env = new ShareTestEnvironment();
        var share = await CreateAsync(env);

        var result = await env.Service.DownloadAsync(share.ShortId, await env.VerifierFor(share.ShortId, share.Code),
            "203.0.113.7", "test-agent", CancellationToken.None);

        Assert.Equal(DownloadStatus.Ok, result.Status);
        Assert.Equal(1, result.RemainingDownloads);
        Assert.Equal(Pdf, ProtocolShareCrypto.Decrypt(result.Content!, await env.KeyFor(share.ShortId, share.Code)));
    }

    [Fact]
    public async Task Download_AcceptsSloppilyTypedShortIdAndCodeFormatting()
    {
        var env = new ShareTestEnvironment();
        var share = await CreateAsync(env);
        var verifier = await env.VerifierFor(share.ShortId, share.Code.ToLowerInvariant());

        var result = await env.Service.DownloadAsync(share.ShortId.ToLowerInvariant(), verifier, null, null,
            CancellationToken.None);

        Assert.Equal(DownloadStatus.Ok, result.Status);
    }

    [Fact]
    public async Task Download_IsLimitedToMaxDownloads()
    {
        var env = new ShareTestEnvironment();
        var share = await CreateAsync(env);
        var verifier = await env.VerifierFor(share.ShortId, share.Code);

        Assert.Equal(DownloadStatus.Ok, (await env.Service.DownloadAsync(share.ShortId, verifier, null, null, default)).Status);
        Assert.Equal(DownloadStatus.Ok, (await env.Service.DownloadAsync(share.ShortId, verifier, null, null, default)).Status);
        Assert.Equal(DownloadStatus.NotAvailable, (await env.Service.DownloadAsync(share.ShortId, verifier, null, null, default)).Status);
        Assert.Equal(2, (await env.Db.ProtocolShares.SingleAsync()).DownloadCount);
    }

    [Fact]
    public async Task Download_WithWrongCode_IsRejected_AndDoesNotConsumeADownload()
    {
        var env = new ShareTestEnvironment();
        var share = await CreateAsync(env);
        var wrong = await env.VerifierFor(share.ShortId, "22222-22222");

        var result = await env.Service.DownloadAsync(share.ShortId, wrong, "203.0.113.7", null, default);

        Assert.Equal(DownloadStatus.NotAvailable, result.Status);
        Assert.Equal(0, (await env.Db.ProtocolShares.SingleAsync()).DownloadCount);
        var log = await env.Db.ShareAccessLogs.SingleAsync(l => l.Outcome == ShareAccessOutcome.CodeRejected);
        Assert.NotNull(log.IpHash);
        Assert.DoesNotContain("203.0.113.7", log.IpHash);
    }

    [Fact]
    public async Task Download_AfterTooManyFailures_LocksTemporarily_EvenForTheCorrectCode()
    {
        var env = new ShareTestEnvironment(o => { o.MaxFailedAttempts = 3; o.LockoutSeconds = 60; });
        var share = await CreateAsync(env);
        var good = await env.VerifierFor(share.ShortId, share.Code);
        var bad = await env.VerifierFor(share.ShortId, "22222-22222");

        for (var i = 0; i < 3; i++)
            await env.Service.DownloadAsync(share.ShortId, bad, null, null, default);

        Assert.Equal(DownloadStatus.RateLimited, (await env.Service.DownloadAsync(share.ShortId, good, null, null, default)).Status);

        env.Time.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(DownloadStatus.Ok, (await env.Service.DownloadAsync(share.ShortId, good, null, null, default)).Status);
    }

    [Fact]
    public async Task Download_ForUnknownShortId_LooksLikeAnyOtherFailure_AndLocksLikeAKnownOne()
    {
        var env = new ShareTestEnvironment(o => o.MaxFailedAttempts = 2);
        var verifier = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        Assert.Equal(DownloadStatus.NotAvailable, (await env.Service.DownloadAsync("ABCDEF", verifier, null, null, default)).Status);
        Assert.Equal(DownloadStatus.NotAvailable, (await env.Service.DownloadAsync("ABCDEF", verifier, null, null, default)).Status);
        Assert.Equal(DownloadStatus.RateLimited, (await env.Service.DownloadAsync("ABCDEF", verifier, null, null, default)).Status);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-base64!!")]
    [InlineData("AAAA")] // Wrong length
    public async Task Download_WithMalformedVerifier_IsRejectedWithoutThrowing(string? verifier)
    {
        var env = new ShareTestEnvironment();
        var share = await CreateAsync(env);

        var result = await env.Service.DownloadAsync(share.ShortId, verifier, null, null, default);

        Assert.Equal(DownloadStatus.NotAvailable, result.Status);
    }

    [Fact]
    public async Task Download_AfterExpiry_IsNotAvailable()
    {
        var env = new ShareTestEnvironment();
        var share = await CreateAsync(env);
        var verifier = await env.VerifierFor(share.ShortId, share.Code);

        env.Time.Advance(TimeSpan.FromMinutes(121));

        Assert.Equal(DownloadStatus.NotAvailable, (await env.Service.DownloadAsync(share.ShortId, verifier, null, null, default)).Status);
    }

    [Fact]
    public async Task Revoke_MakesShareUnavailable_AndDeletesTheObject()
    {
        var env = new ShareTestEnvironment();
        var share = await CreateAsync(env);
        var verifier = await env.VerifierFor(share.ShortId, share.Code);

        Assert.True(await env.Service.RevokeAsync("proto-1", share.Id, Actor, default));

        Assert.Empty(env.Store.Objects);
        Assert.Equal(DownloadStatus.NotAvailable, (await env.Service.DownloadAsync(share.ShortId, verifier, null, null, default)).Status);
        Assert.False(await env.Service.RevokeAsync("proto-1", share.Id, Actor, default)); // Already revoked
    }

    [Fact]
    public async Task Revoke_ForADifferentProtocol_IsRefused()
    {
        var env = new ShareTestEnvironment();
        var share = await CreateAsync(env);

        Assert.False(await env.Service.RevokeAsync("other-protocol", share.Id, Actor, default));
        Assert.Single(env.Store.Objects);
    }

    [Fact]
    public async Task RevokeAllForProtocol_RevokesEveryActiveShareOfThatProtocolOnly()
    {
        var env = new ShareTestEnvironment();
        await CreateAsync(env, "proto-1");
        await CreateAsync(env, "proto-1");
        var other = await CreateAsync(env, "proto-2");

        Assert.Equal(2, await env.Service.RevokeAllForProtocolAsync("proto-1", Actor, default));

        Assert.Empty(await env.Service.ListActiveAsync("proto-1", default));
        Assert.Single(await env.Service.ListActiveAsync("proto-2", default));
        Assert.Equal($"shares/{other.ShortId}.bin", Assert.Single(env.Store.Objects).Key);
    }

    [Fact]
    public async Task Create_IsCappedPerProtocol()
    {
        var env = new ShareTestEnvironment(o => o.MaxActiveSharesPerProtocol = 2);
        await CreateAsync(env);
        await CreateAsync(env);

        var third = await env.Service.CreateAsync("proto-1", Actor, Pdf, default);

        Assert.Equal(CreateShareStatus.TooManyActiveShares, third.Status);
    }

    [Theory]
    [InlineData(false, "K4T")]
    [InlineData(true, "")]
    [InlineData(true, "K4")]
    [InlineData(true, "K0T")] // "0" is not allowed
    public async Task Create_WhenDisabledOrMisconfigured_IsRefused(bool enabled, string instanceId)
    {
        var env = new ShareTestEnvironment(o => { o.Enabled = enabled; o.InstanceId = instanceId; });

        var result = await env.Service.CreateAsync("proto-1", Actor, Pdf, default);

        Assert.Equal(CreateShareStatus.Disabled, result.Status);
        Assert.Empty(env.Store.Objects);
    }

    [Fact]
    public async Task Meta_ForKnownShare_ReturnsItsSalt_AndForUnknownAStableFakeOfTheSameShape()
    {
        var env = new ShareTestEnvironment();
        var share = await CreateAsync(env);

        var real = await env.Service.GetMetaAsync(share.ShortId, default);
        var fake1 = await env.Service.GetMetaAsync("ZZZZZZ", default);
        var fake2 = await env.Service.GetMetaAsync("ZZZZZZ", default);
        var fakeOther = await env.Service.GetMetaAsync("YYYYYY", default);

        Assert.Equal((await env.Db.ProtocolShares.SingleAsync()).Salt, real.Salt);
        Assert.Equal(16, fake1.Salt.Length);
        Assert.Equal(fake1.Salt, fake2.Salt); // Always the same, so that nobody notices that it is fake
        Assert.NotEqual(fake1.Salt, fakeOther.Salt);
        Assert.Equal(real.Iterations, fake1.Iterations);
    }

    [Fact]
    public async Task Meta_ForExpiredShare_LooksLikeAnUnknownOne()
    {
        var env = new ShareTestEnvironment();
        var share = await CreateAsync(env);
        var realSalt = (await env.Service.GetMetaAsync(share.ShortId, default)).Salt;

        env.Time.Advance(TimeSpan.FromMinutes(121));

        Assert.NotEqual(realSalt, (await env.Service.GetMetaAsync(share.ShortId, default)).Salt);
    }

    [Fact]
    public async Task Cleanup_RemovesDeadSharesAndTheirObjects_KeepsLiveOnes_AndPurgesOldAuditRows()
    {
        var env = new ShareTestEnvironment(o => o.AuditRetentionDays = 30);
        var expired = await CreateAsync(env, "old");
        env.Time.Advance(TimeSpan.FromMinutes(121));
        var live = await CreateAsync(env, "new");

        var removed = await env.Service.CleanupAsync(default);

        Assert.Equal(1, removed);
        Assert.DoesNotContain($"shares/{expired.ShortId}.bin", env.Store.Objects.Keys);
        Assert.Contains($"shares/{live.ShortId}.bin", env.Store.Objects.Keys);
        Assert.Equal(live.ShortId, (await env.Db.ProtocolShares.SingleAsync()).ShortId);

        env.Time.Advance(TimeSpan.FromDays(31));
        await env.Service.CleanupAsync(default);
        Assert.Empty(await env.Db.ShareAccessLogs.ToListAsync());
    }

    [Fact]
    public async Task Cleanup_RemovesUsedUpShares()
    {
        var env = new ShareTestEnvironment(o => o.MaxDownloads = 1);
        var share = await CreateAsync(env);
        await env.Service.DownloadAsync(share.ShortId, await env.VerifierFor(share.ShortId, share.Code), null, null, default);

        Assert.Equal(1, await env.Service.CleanupAsync(default));
        Assert.Empty(env.Store.Objects);
    }
}
