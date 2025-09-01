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
        { //todo: this has to be filles before testing:
            AuthUrl = "",
            AuthIssuer = "",
            AuthClientId = "",
            AuthClientSecret = "",
            AuthLogoutUrl = "",
            CertsUrl = "",
        };
        Assert.Equivalent(JsonConvert.DeserializeAnonymousType(content, actual),
            actual);
    }

    [Fact]
    public async Task Test_Regex()
    {
        using var client = _fixture.AuthenticatedClient;
        var res = await client.GetAsync("v1.0/regex");
        var content = await res.Content.ReadAsStringAsync();
        Assert.True(res.IsSuccessStatusCode);
        var actual = new[]
        {
            new { Name = "Heartrate", Regex = "^([0-2]?\\d{1,2}|300)$", Unit = "bpm" },
            new { Name = "Puls", Regex = "^([0-2]?\\d{1,2}|300)$", Unit = "bpm" },
            new { Name = "Temperatur", Regex = "^(2[0-9]|3[0-9]|4[0-5])(\\.\\d{1,2})?$", Unit = "°C" },
            new { Name = "NIBP", Regex = "^(\\d{2,3})\\/(\\d{2,3})(\\(\\d{2,3}\\))?$", Unit = "mmHg" },
            new { Name = "IBP", Regex = "^(\\d{2,3})\\/(\\d{2,3})(\\(\\d{2,3}\\))?$", Unit = "mmHg" },
            new { Name = "SpO2", Regex = "^(100|\\d{1,2})$", Unit = "%" },
            new { Name = "SPCO", Regex = "^(100|\\d{1,2})$", Unit = "%" },
            new { Name = "etCO2", Regex = "^(\\d{1,2,3})$", Unit = "mmHg" },
            new { Name = "BZ", Regex = "^\\d{1,3}(\\.\\d{1,2})?|HIGH|LOW$", Unit = "mg/dl" },
            new { Name = "AF", Regex = "^(100|\\d{1,2})$", Unit = "1/min" },
            new { Name = "Gender", Regex = "^(?i)[MWDU]$", Unit = "" }
        };
        Assert.Equivalent(JsonConvert.DeserializeAnonymousType(content, actual),
            actual);
    }
}
