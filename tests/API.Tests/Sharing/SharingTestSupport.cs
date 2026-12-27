using System.Collections.Concurrent;
using API.Services.Sharing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace API.Tests.Sharing;

internal sealed class InMemoryShareObjectStore : IShareObjectStore
{
    public ConcurrentDictionary<string, byte[]> Objects { get; } = new(StringComparer.Ordinal);

    public Task PutAsync(string key, byte[] content, CancellationToken ct)
    {
        Objects[key] = content;
        return Task.CompletedTask;
    }

    public Task<byte[]?> GetAsync(string key, CancellationToken ct)
        => Task.FromResult(Objects.TryGetValue(key, out var v) ? v : null);

    public Task<bool> DeleteAllVersionsAsync(string key)
    {
        Objects.TryRemove(key, out _);
        return Task.FromResult(true);
    }
}

internal sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now = new(2026, 9, 25, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

internal sealed class ShareTestEnvironment
{
    public ApplicationDbContext Db { get; }
    public InMemoryShareObjectStore Store { get; } = new();
    public ManualTimeProvider Time { get; } = new();
    public ProtocolSharingOptions Options { get; }
    public ProtocolShareService Service { get; }

    public ShareTestEnvironment(Action<ProtocolSharingOptions>? configure = null)
    {
        Db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
        Options = new ProtocolSharingOptions
        {
            Enabled = true,
            InstanceId = "K4T",
            ShortLinkBaseUrl = "https://share.example.test",
            Pbkdf2Iterations = 1000, // Low, so that the tests are fast
            HmacSecret = "test-secret",
        };
        configure?.Invoke(Options);
        Service = new ProtocolShareService(Db, Store, Microsoft.Extensions.Options.Options.Create(Options),
            new ShareAttemptGuard(), Time, NullLogger<ProtocolShareService>.Instance);
    }

    // Does the same as the browser.
    public async Task<string> VerifierFor(string shortId, string code)
    {
        var meta = await Service.GetMetaAsync(shortId, CancellationToken.None);
        var (_, verifier) = ProtocolShareCrypto.DeriveKeys(ProtocolShareCrypto.NormalizeCode(code)!, meta.Salt, meta.Iterations);
        return Convert.ToBase64String(verifier);
    }

    public async Task<byte[]> KeyFor(string shortId, string code)
    {
        var meta = await Service.GetMetaAsync(shortId, CancellationToken.None);
        return ProtocolShareCrypto.DeriveKeys(ProtocolShareCrypto.NormalizeCode(code)!, meta.Salt, meta.Iterations).Key;
    }
}
