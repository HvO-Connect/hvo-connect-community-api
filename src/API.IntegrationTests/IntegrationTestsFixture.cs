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

    public IServiceProvider Services => _hostBuilder?.Services ?? throw new InvalidOperationException("Test host not initialized. Call InitializeAsync()");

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

        Environment.SetEnvironmentVariable("AUTH_PROVIDER_ID", "keycloak");
        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", PostgresConnectionString);
        Environment.SetEnvironmentVariable("OpenSearch__Uri", OpenSearchUri.ToString());

        var hostBuilder = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.UseSetting("DBConnectionString", this.PostgresConnectionString);
                builder.UseSetting("OpenSearchUrl", this.OpenSearchUri);
                builder.UseSetting("AuthProviderId", "keycloak");
                builder.UseSetting("ClientId", TestAuthSettings.ClientId);
                builder.UseSetting("ClientSecret", TestAuthSettings.ClientSecretOrPlaceholder);
                builder.UseSetting("Authority", TestAuthSettings.Authority);
                builder.UseSetting("KeycloakEndpoint", TestAuthSettings.AdminUrl);
                builder.UseSetting("MinioUrl", this.MinioUrl);
                builder.UseSetting("MinioAccessKey", this.MinioAccessKey);
                builder.UseSetting("MinioSecretKey", this.MinioSecretKey);
            });
        _hostBuilder = hostBuilder;
    }

    public async Task<string?> GetAccessToken(CancellationToken cancellationToken = default)
    {
        var httpClientHandler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
        };
        var httpClient = new HttpClient(httpClientHandler);

        // Attempt 1: password grant (for user tests)
        var passwordParameters = new Dictionary<string, string>()
        {
            { "client_id", TestAuthSettings.ClientId },
            { "client_secret", TestAuthSettings.ClientSecret },
            { "grant_type", "password" },
            { "username", TestAuthSettings.Username },
            { "password", TestAuthSettings.Password }
        };

        var content = new FormUrlEncodedContent(passwordParameters);
        var response = await httpClient.PostAsync(
            TestAuthSettings.TokenUrl,
            content,
            cancellationToken);

        if (response.IsSuccessStatusCode)
        {
            var contentToken = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return JsonNode.Parse(contentToken)?["access_token"]?.ToString();
        }

        // Attempt 2: client credentials (if the password grant fails)
        var clientCredentialsParameters = new Dictionary<string, string>()
        {
            { "client_id", TestAuthSettings.ClientId },
            { "client_secret", TestAuthSettings.ClientSecret },
            { "grant_type", "client_credentials" }
        };

        var clientCredContent = new FormUrlEncodedContent(clientCredentialsParameters);
        var clientCredResponse = await httpClient.PostAsync(
            TestAuthSettings.TokenUrl,
            clientCredContent,
            cancellationToken);

        if (clientCredResponse.IsSuccessStatusCode)
        {
            var contentToken = await clientCredResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return JsonNode.Parse(contentToken)?["access_token"]?.ToString();
        }

        var passwordError = await response.Content.ReadAsStringAsync(cancellationToken);
        var clientCredError = await clientCredResponse.Content.ReadAsStringAsync(cancellationToken);

        var errorMessage = $"Failed to obtain access token from Keycloak using both authentication methods.\n\n" +
                         $"Password Grant Error (Status: {response.StatusCode}):\n{passwordError}\n\n" +
                         $"Client Credentials Grant Error (Status: {clientCredResponse.StatusCode}):\n{clientCredError}\n\n" +
                         $"Please ensure:\n" +
                         $"1. The Keycloak server at '{TestAuthSettings.Authority}' is accessible\n" +
                         $"2. The test user exists and is fully configured (no pending actions)\n" +
                         $"3. The client '{TestAuthSettings.ClientId}' is configured with the correct secret and grant types enabled\n" +
                         $"4. The client has 'Direct Access Grants' and 'Service Accounts' enabled in Keycloak";
        throw new InvalidOperationException(errorMessage);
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
        if (!root.TryGetProperty("groups", out var groupsElement))
        {
            yield break;
        }

        if (groupsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var group in groupsElement.EnumerateArray())
            {
                yield return group.ToString();
            }
        }
        else if (groupsElement.ValueKind == JsonValueKind.String)
        {
            yield return groupsElement.GetString() ?? string.Empty;
        }
    }
}
