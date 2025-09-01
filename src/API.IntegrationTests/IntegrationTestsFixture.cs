using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.Minio;
using Testcontainers.PostgreSql;

namespace API.IntegrationTests;

public class IntegrationTestsFixture : IAsyncLifetime
{
    public PostgreSqlContainer PostgreSqlContainer { get; private set; }
    public IContainer OpenSearchContainer { get; private set; }

    public string PostgresConnectionString => PostgreSqlContainer.GetConnectionString();

    public string OpenSearchUri =>
        $"http://{OpenSearchContainer.Hostname}:{OpenSearchContainer.GetMappedPublicPort(9200)}";

    public string MinioUrl => MinioContainer.GetConnectionString().Trim('/').Replace("http://", string.Empty);
    public string MinioAccessKey => MinioContainer.GetAccessKey();
    public string MinioSecretKey => MinioContainer.GetSecretKey();

    private WebApplicationFactory<Program>? _hostBuilder;

    public HttpClient Client =>
        this._hostBuilder.CreateClient();

    public HttpClient AuthenticatedClient =>
        this.GetAuthenticatedClient().Result;

    private async Task<HttpClient> GetAuthenticatedClient()
    {
        var client = this._hostBuilder?.CreateClient();
        if (client == null)
        {
            throw new InvalidOperationException("Client is null");
        }

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await this.GetAccessToken());
        return client;
    }

    public IntegrationTestsFixture()
    {
        using var outputConsumer = Consume.RedirectStdoutAndStderrToConsole();
        PostgreSqlContainer = new PostgreSqlBuilder().WithImage("docker.io/library/postgres:16.1-alpine")
            .WithDatabase("hvo-test")
            .WithUsername("testuser").WithPassword("testpass").Build();

        OpenSearchContainer = new ContainerBuilder().WithImage("docker.io/opensearchproject/opensearch:2.13.0")
            .WithEnvironment("DISABLE_INSTALL_DEMO_CONFIG", "true")
            .WithEnvironment("cluster.name", "opensearch-test-cluster")
            .WithEnvironment("discovery.type", "single-node").WithEnvironment("DISABLE_SECURITY_PLUGIN", "true")
            .WithPortBinding("9200", true).WithOutputConsumer(outputConsumer)
            .Build();

        MinioContainer = new MinioBuilder().WithImage("docker.io/minio/minio:RELEASE.2024-06-04T19-20-08Z")
            .WithEnvironment("MINIO_ACCESS_KEY", "magical_hvo_minio_access_key")
            .WithEnvironment("MINIO_SECRET_KEY", "magical_hvo_minio_secret_key")
            .WithPortBinding(9000, true).WithName("minio").WithOutputConsumer(outputConsumer).Build();
    }

    public MinioContainer MinioContainer { get; set; }

    public async Task InitializeAsync()
    {
        await PostgreSqlContainer.StartAsync();
        await OpenSearchContainer.StartAsync();
        await MinioContainer.StartAsync();

        Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request =>
            request.ForPath($"{OpenSearchUri}/_cluster/health")
                .ForStatusCodeMatching(statusCode => statusCode == HttpStatusCode.OK));
        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", PostgresConnectionString);
        Environment.SetEnvironmentVariable("OpenSearch__Uri", OpenSearchUri.ToString());

        var hostBuilder = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing"); // Use a separate environment
                builder.UseSetting("DBConnectionString", this.PostgresConnectionString);
                builder.UseSetting("OpenSearchUrl", this.OpenSearchUri);
                //todo: this has to be filles before testing:
                builder.UseSetting("ClientId", "");
                builder.UseSetting("ClientSecret", "");
                builder.UseSetting("Authority", "");
                builder.UseSetting("KeycloakEndpoint","");
                builder.UseSetting("MinioUrl", this.MinioUrl);
                builder.UseSetting("MinioAccessKey", this.MinioAccessKey);
                builder.UseSetting("MinioSecretKey", this.MinioSecretKey);
            });
        _hostBuilder = hostBuilder;
    }

    public async Task<string?> GetAccessToken(CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, string>()
        {//todo: this has to be filles before testing:
            { "client_id", "" },
            { "client_secret", "" },
            { "grant_type", "password" },
            { "username", "" },
            { "password", "" }
        };

        var content = new FormUrlEncodedContent(parameters);
        //todo: this url has to be changed before testing:
        var response = await new HttpClient().PostAsync(
                "https://hvo-auth.domain.de/realms/hvo/protocol/openid-connect/token", content,
                cancellationToken);
        if (response.IsSuccessStatusCode)
        {
            var contentToken = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return JsonNode.Parse(contentToken)?["access_token"]?.ToString();
        }
        else
        {
            var error = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new Exception($"Failed to obtain access token: {error}");
        }
    }

    public async Task DisposeAsync()
    {
        await PostgreSqlContainer.StopAsync();
        await OpenSearchContainer.StopAsync();
    }

    public static async Task<JsonDocument> GetInfoJsonForClientAsync(HttpClient client)
    {
        var response = await client.GetAsync("/v1.0/auth/info")!;
        response.EnsureSuccessStatusCode();
        var content = await response.Content.ReadAsStringAsync();
        var document = JsonDocument.Parse(content);
        return document;
    }

    public static IEnumerable<string> GetGroupIdsFromInfoJson(JsonDocument document)
    {
        var root = document.RootElement;
        if ((!root.TryGetProperty("groups", out var groupsElement) || groupsElement.ValueKind != JsonValueKind.Array) &&
            groupsElement.ValueKind != JsonValueKind.String)
        {
            yield return groupsElement.GetRawText();
        }

        foreach (var group in groupsElement.EnumerateArray())
        {
            yield return group.ToString();
        }
    }
}
