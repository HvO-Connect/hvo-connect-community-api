using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using API.Controllers;
using API.Services.Sharing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace API.Tests.Sharing;

// Tests the public endpoints with a real server, but without database, OpenSearch and MinIO.
internal sealed class PublicShareHost : IAsyncDisposable
{
    public const string ViewerOrigin = "https://share.example.test";
    private static readonly byte[] Pdf = System.Text.Encoding.ASCII.GetBytes("%PDF-1.7 public endpoint test");

    private readonly WebApplication _app;
    public HttpClient Client { get; }
    public InMemoryShareObjectStore Store { get; }
    public string DbName { get; }

    private sealed class OnlyPublicShareController : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            feature.Controllers.Clear();
            feature.Controllers.Add(typeof(PublicShareController).GetTypeInfo());
        }
    }

    private PublicShareHost(WebApplication app, InMemoryShareObjectStore store, string dbName)
    {
        _app = app;
        Store = store;
        DbName = dbName;
        Client = app.GetTestClient();
    }

    public static async Task<PublicShareHost> StartAsync(Dictionary<string, string?>? overrides = null)
    {
        var store = new InMemoryShareObjectStore();
        var dbName = Guid.NewGuid().ToString();

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        var settings = new Dictionary<string, string?>
        {
            ["ProtocolSharing:Enabled"] = "true",
            ["ProtocolSharing:InstanceId"] = "K4T",
            ["ProtocolSharing:ShortLinkBaseUrl"] = ViewerOrigin,
            ["ProtocolSharing:ViewerOrigins:0"] = ViewerOrigin,
            ["ProtocolSharing:Pbkdf2Iterations"] = "1000",
            ["ProtocolSharing:MaxFailedAttempts"] = "3",
            ["ProtocolSharing:HmacSecret"] = "test-secret",
        };
        foreach (var (k, v) in overrides ?? [])
            settings[k] = v;
        builder.Configuration.AddInMemoryCollection(settings);

        builder.Services.AddProtocolSharing(builder.Configuration);
        // Must be replaced, otherwise the start fails without MinIO.
        builder.Services.Replace(ServiceDescriptor.Singleton<IShareObjectStore>(store));
        builder.Services.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase(dbName));
        builder.Services.AddControllers()
            .ConfigureApplicationPartManager(m => m.FeatureProviders.Add(new OnlyPublicShareController()));

        var app = builder.Build();
        app.UseRouting();
        app.UseCors();
        app.UseRateLimiter();
        app.MapControllers();
        await app.StartAsync();
        return new PublicShareHost(app, store, dbName);
    }

    public async Task<CreatedShare> CreateShareAsync()
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<ProtocolShareService>()
            .CreateAsync("proto-1", Guid.NewGuid(), Pdf, CancellationToken.None);
        Assert.Equal(CreateShareStatus.Created, result.Status);
        return result.Share!;
    }

    // Does the same as the browser.
    public async Task<string> VerifierAsync(string shortId, string code)
    {
        var meta = await Client.GetFromJsonAsync<ShareMetaResponse>($"/s/{shortId}/meta");
        var (_, verifier) = ProtocolShareCrypto.DeriveKeys(ProtocolShareCrypto.NormalizeCode(code)!,
            Convert.FromBase64String(meta!.Salt), meta.Iterations);
        return Convert.ToBase64String(verifier);
    }

    public Task<HttpResponseMessage> DownloadAsync(string shortId, string? verifier, string? origin = ViewerOrigin)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/s/{shortId}/download")
        {
            Content = JsonContent.Create(new { verifier }),
        };
        if (origin is not null)
            request.Headers.Add("Origin", origin);
        return Client.SendAsync(request);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.DisposeAsync();
    }

    public static byte[] PdfBytes => Pdf;
}

public class PublicShareControllerTests
{
    [Fact]
    public async Task Meta_ForALiveShare_ReturnsSaltAndIterations_UncachedAndCookieFree()
    {
        await using var host = await PublicShareHost.StartAsync();
        var share = await host.CreateShareAsync();

        var response = await host.Client.GetAsync($"/s/{share.ShortId}/meta");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.False(response.Headers.Contains("Set-Cookie"));
        var meta = (await response.Content.ReadFromJsonAsync<ShareMetaResponse>())!;
        Assert.Equal(16, Convert.FromBase64String(meta.Salt).Length);
        Assert.Equal(1000, meta.Iterations);
    }

    [Fact]
    public async Task Meta_ForAnUnknownId_LooksLikeALiveOne()
    {
        await using var host = await PublicShareHost.StartAsync();
        var share = await host.CreateShareAsync();

        var real = await host.Client.GetAsync($"/s/{share.ShortId}/meta");
        var fake = await host.Client.GetAsync("/s/ZZZZZZ/meta");

        Assert.Equal(real.StatusCode, fake.StatusCode);
        Assert.Equal(real.Content.Headers.ContentType, fake.Content.Headers.ContentType);
        var fakeMeta = (await fake.Content.ReadFromJsonAsync<ShareMetaResponse>())!;
        Assert.Equal(16, Convert.FromBase64String(fakeMeta.Salt).Length);
    }

    [Fact]
    public async Task Download_WithTheRightCode_ReturnsTheEncryptedFile_AndExposesTheCounters()
    {
        await using var host = await PublicShareHost.StartAsync();
        var share = await host.CreateShareAsync();
        var verifier = await host.VerifierAsync(share.ShortId, share.Code);

        var response = await host.DownloadAsync(share.ShortId, verifier);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/octet-stream", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("1", response.Headers.GetValues("X-Share-Remaining").Single());
        Assert.True(DateTimeOffset.TryParse(response.Headers.GetValues("X-Share-Expires").Single(), out _));
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());

        // The browser can only read these headers if the server allows it.
        var exposed = response.Headers.GetValues("Access-Control-Expose-Headers").Single();
        Assert.Contains("X-Share-Remaining", exposed);
        Assert.Contains("X-Share-Expires", exposed);

        var meta = await host.Client.GetFromJsonAsync<ShareMetaResponse>($"/s/{share.ShortId}/meta");
        var (key, _) = ProtocolShareCrypto.DeriveKeys(share.Code, Convert.FromBase64String(meta!.Salt), meta.Iterations);
        Assert.Equal(PublicShareHost.PdfBytes, ProtocolShareCrypto.Decrypt(await response.Content.ReadAsByteArrayAsync(), key));
    }

    [Fact]
    public async Task Download_FailuresAreIndistinguishable_WrongCodeUnknownIdAndMissingVerifier()
    {
        await using var host = await PublicShareHost.StartAsync();
        var share = await host.CreateShareAsync();
        var wrong = await host.VerifierAsync(share.ShortId, "22222-22222");

        var wrongCode = await host.DownloadAsync(share.ShortId, wrong);
        var unknownId = await host.DownloadAsync("ZZZZZZ", wrong);
        var noVerifier = await host.DownloadAsync(share.ShortId, null);

        foreach (var response in new[] { wrongCode, unknownId, noVerifier })
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(string.Empty, await response.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task Download_IsLimitedToTwoSuccessfulRetrievals()
    {
        await using var host = await PublicShareHost.StartAsync();
        var share = await host.CreateShareAsync();
        var verifier = await host.VerifierAsync(share.ShortId, share.Code);

        Assert.Equal(HttpStatusCode.OK, (await host.DownloadAsync(share.ShortId, verifier)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.DownloadAsync(share.ShortId, verifier)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.DownloadAsync(share.ShortId, verifier)).StatusCode);
    }

    [Fact]
    public async Task Download_AfterRepeatedWrongCodes_ReturnsTooManyRequests_WithRetryAfter()
    {
        await using var host = await PublicShareHost.StartAsync();
        var share = await host.CreateShareAsync();
        var wrong = await host.VerifierAsync(share.ShortId, "22222-22222");

        for (var i = 0; i < 3; i++)
            await host.DownloadAsync(share.ShortId, wrong);

        var locked = await host.DownloadAsync(share.ShortId, await host.VerifierAsync(share.ShortId, share.Code));
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
        Assert.True(locked.Headers.Contains("Retry-After"));
        Assert.Contains("Retry-After", locked.Headers.GetValues("Access-Control-Expose-Headers").Single());
    }

    [Fact]
    public async Task Cors_AllowsTheViewerOrigin_AndNoOtherOrigin()
    {
        await using var host = await PublicShareHost.StartAsync();
        var share = await host.CreateShareAsync();

        var fromViewer = await host.Client.SendAsync(WithOrigin($"/s/{share.ShortId}/meta", PublicShareHost.ViewerOrigin));
        var fromEvil = await host.Client.SendAsync(WithOrigin($"/s/{share.ShortId}/meta", "https://evil.example"));

        Assert.Equal(PublicShareHost.ViewerOrigin, fromViewer.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.False(fromViewer.Headers.Contains("Access-Control-Allow-Credentials"), "no credentials for this policy");
        Assert.False(fromEvil.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Cors_Preflight_AllowsOnlyWhatTheViewerNeeds()
    {
        await using var host = await PublicShareHost.StartAsync();

        HttpRequestMessage Preflight(string origin, string method) => new(HttpMethod.Options, "/s/ABCDEF/download")
        {
            Headers =
            {
                { "Origin", origin },
                { "Access-Control-Request-Method", method },
                { "Access-Control-Request-Headers", "content-type" },
            },
        };

        var ok = await host.Client.SendAsync(Preflight(PublicShareHost.ViewerOrigin, "POST"));
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        Assert.Equal(PublicShareHost.ViewerOrigin, ok.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains("POST", ok.Headers.GetValues("Access-Control-Allow-Methods").Single());
        Assert.DoesNotContain("DELETE", ok.Headers.GetValues("Access-Control-Allow-Methods").Single());
        Assert.False(ok.Headers.Contains("Access-Control-Allow-Credentials"));

        var wrongOrigin = await host.Client.SendAsync(Preflight("https://evil.example", "POST"));
        Assert.False(wrongOrigin.Headers.Contains("Access-Control-Allow-Origin"));

        var wrongMethod = await host.Client.SendAsync(Preflight(PublicShareHost.ViewerOrigin, "DELETE"));
        Assert.False(wrongMethod.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task WhenSharingIsDisabled_EveryEndpointIsNotFound()
    {
        await using var host = await PublicShareHost.StartAsync(new() { ["ProtocolSharing:Enabled"] = "false" });

        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync("/s/ABCDEF/meta")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.DownloadAsync("ABCDEF", "x")).StatusCode);
    }

    [Fact]
    public async Task PerIpBudget_IsEnforcedOnTheAnonymousEndpoints()
    {
        await using var host = await PublicShareHost.StartAsync(new() { ["ProtocolSharing:PublicRequestsPerMinute"] = "5" });

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 7; i++)
            statuses.Add((await host.Client.GetAsync("/s/ABCDEF/meta")).StatusCode);

        Assert.Equal(5, statuses.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(2, statuses.Count(s => s == HttpStatusCode.TooManyRequests));
    }

    [Fact]
    public async Task MalformedBody_IsAClientError_NeverAServerError()
    {
        await using var host = await PublicShareHost.StartAsync();

        var notJson = await host.Client.PostAsync("/s/ABCDEF/download", new StringContent("not json", System.Text.Encoding.UTF8, "application/json"));
        var noBody = await host.Client.PostAsync("/s/ABCDEF/download", null);

        Assert.InRange((int)notJson.StatusCode, 400, 499);
        Assert.InRange((int)noBody.StatusCode, 400, 499);
    }

    private static HttpRequestMessage WithOrigin(string url, string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("Origin", origin);
        return request;
    }
}
