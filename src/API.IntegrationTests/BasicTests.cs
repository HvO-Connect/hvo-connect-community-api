using System.Net.Http.Headers;
using Newtonsoft.Json;
using Xunit.Abstractions;

namespace API.IntegrationTests;

[Collection("Integration Tests")]
public class BasicTests
{
    private readonly IntegrationTestsFixture _fixture;
    private readonly ITestOutputHelper _output;

    public BasicTests(IntegrationTestsFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;
    }

    [Fact]
    public async Task Test_Health()
    {
        // Example test to confirm the setup is working
        var response = await _fixture.Client?.GetAsync("/health")!;
        response.EnsureSuccessStatusCode();

        var content = await response.Content.ReadAsStringAsync();
        Assert.NotNull(content);
    }

    [Fact]
    public async Task Test_Auth()
    {
        var client = _fixture.AuthenticatedClient;
        var response = await client.GetAsync("/v1.0/auth/info")!;
        var content = await response.Content.ReadAsStringAsync();
        response.EnsureSuccessStatusCode();
        Assert.NotNull(content);
    }

    [Fact]
    public async Task Test_Auth_Unauthorized()
    {
        var response = await _fixture.Client?.GetAsync("/v1.0/auth/info")!;

        _ = await response.Content.ReadAsStringAsync();
        Assert.False(response.IsSuccessStatusCode);
    }

    [Fact]
    public async Task Test_Auth_UnAuthModifiedJWT()
    {
        using var client = _fixture.AuthenticatedClient;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            _fixture.AuthenticatedClient?.DefaultRequestHeaders.Authorization?.Parameter + "A destructive change");
        var response = await client.GetAsync("/v1.0/auth/info")!;
        var content = await response.Content.ReadAsStringAsync();
        Assert.False(response.IsSuccessStatusCode);
    }

    [Fact]
    public async Task Test_Metadata()
    {
        using var client = _fixture.Client;
        var res = await client.GetAsync("v1.0/meta");
        var content = await res.Content.ReadAsStringAsync();
        Assert.True(res.IsSuccessStatusCode);
        var actual = new
        {
            AuthUrl = TestAuthSettings.TokenUrl,
            AuthIssuer = TestAuthSettings.Authority,
            AuthClientId = TestAuthSettings.ClientId,
            AuthLogoutUrl = TestAuthSettings.Authority + "protocol/openid-connect/logout",
            CertsUrl = TestAuthSettings.Authority + "protocol/openid-connect/certs",
        };
        Assert.Equivalent(JsonConvert.DeserializeAnonymousType(content, actual),
            actual);
    }
}
