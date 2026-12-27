using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http.Json;
using System.Reactive.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using HVO.Domain;
using Minio;
using Minio.DataModel.Args;
using Xunit;
using Xunit.Abstractions;
using Action = HVO.Domain.Action;

namespace API.IntegrationTests.TemplateTests;

[Collection("Integration Tests")]
public class BasicTemplateTests
{
    private readonly IntegrationTestsFixture _fixture;

    private const string BucketName = "templates";
    private readonly ITestOutputHelper _output;
    private readonly IMinioClient _minioClient;

    public BasicTemplateTests(IntegrationTestsFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;
        _minioClient = new MinioClient().WithCredentials(this._fixture.MinioAccessKey, this._fixture.MinioSecretKey)
            .WithEndpoint(this._fixture.MinioUrl).WithSSL(false).Build();
    }

    public static IEnumerable<object[]> TemplateCreateTestData()
    {
        yield return ["Test", "Test", Array.Empty<Schema>(), Array.Empty<Action>()];
    }

    [Theory]
    [MemberData(nameof(TemplateCreateTestData))]
    public async Task Test_Template_Create(string name, string description, ICollection<Schema> schemas,
        ICollection<Action> actions)
    {
        var client = _fixture.AuthenticatedClient;
        var jsonDoc = await IntegrationTestsFixture.GetInfoJsonForClientAsync(client);
        var allGroupIds = IntegrationTestsFixture.GetGroupIdsFromInfoJson(jsonDoc);
        var groupIds = allGroupIds.Where(x =>
        {
            var element = jsonDoc.RootElement.GetProperty("group_roles");
            if (element.ValueKind == JsonValueKind.Array)
            {
                return (element.Deserialize<string[]>() ?? throw new InvalidOperationException()).Any(y =>
                    y.StartsWith(x));
            }
            else
            {
                var desElement = element.Deserialize<string>();
                return desElement is not null && desElement.StartsWith(x);
            }
        }).ToArray();
        var inputModel =
            new TemplateModel
            {
                Language = "de-de",
                Name = name,
                Description = description,
                Schema = schemas.ToList(),
                NameFieldOfProtocol =
                    schemas.SelectMany(schema => schema.Elements).Select(element => element.ID).ToList(),
                Actions = actions.ToList(),
                GroupIds = groupIds
            };
        var expectedOutput = new TemplateOwner
        {
            templateModel = new TemplateModel
            {
                Language = "de-de",
                Name = name,
                Description = description,
                Schema = schemas.ToList(),
                Actions = actions.ToList(),
                GroupIds = groupIds
            }
        };

        var response = await client?.PostAsJsonAsync("/v1.0/template", inputModel)!;
        _output.WriteLine(await response.Content.ReadAsStringAsync());
        response.EnsureSuccessStatusCode();
        var id = await response.Content.ReadAsStringAsync();

        // TODO: the auth headers are missing after the first request
        var client2 = _fixture.AuthenticatedClient;
        var expectedResponse = await client2.GetAsync($"/v1.0/template/{id}")!;
        var content = await expectedResponse.Content.ReadAsStringAsync();
        expectedResponse.EnsureSuccessStatusCode();
        Assert.NotNull(content);
        // The id has to be lowercase.
        var actualOutput = JsonSerializer.Deserialize<TemplateOwner[]>(content,
            new JsonSerializerOptions() { PropertyNameCaseInsensitive = true });
        Assert.NotNull(actualOutput);
        Assert.Single(actualOutput);
        var actualOutputDoc = actualOutput.First();
        Assert.Equivalent(inputModel.Name, actualOutputDoc.templateModel.Name);
        Assert.Equivalent(inputModel.Description, actualOutputDoc.templateModel.Description);
        Assert.Equivalent(inputModel.Schema, actualOutputDoc?.templateModel.Schema);
        Assert.Equivalent(inputModel.Actions, actualOutputDoc?.templateModel.Actions);
        Assert.Equal(0, actualOutputDoc?.version);
        Assert.NotNull(actualOutputDoc?.Id);
        Assert.NotNull(actualOutputDoc.userID);
        Assert.NotNull(actualOutputDoc.groupID);

        var client3 = _fixture.AuthenticatedClient;
        var putRes = await client3?.PutAsJsonAsync($"/v1.0/template/{id}", inputModel)!;
        var tcs = new TaskCompletionSource<string>();
        // Every version has its own key: "{id}/v0" after the post and "{id}/v1" after the put.
        var minioObject = await _minioClient.GetObjectAsync(new GetObjectArgs().WithObject($"{id}/v1")
            .WithBucket(BucketName).WithCallbackStream(stream =>
            {
                using var reader = new StreamReader(stream, Encoding.UTF8);
                var content = reader.ReadToEnd();
                tcs.SetResult(content);
            }));
        var retrievedModel = JsonSerializer.Deserialize<TemplateOwner>(await tcs.Task);
        Assert.Equivalent(inputModel, retrievedModel?.templateModel);
        Assert.Equal(JsonSerializer.Serialize(inputModel), JsonSerializer.Serialize(retrievedModel?.templateModel));
        Assert.NotStrictEqual(inputModel, retrievedModel?.templateModel);
        // The prefix matches the keys of both versions.
        var a = _minioClient.ListObjectsEnumAsync(new ListObjectsArgs().WithRecursive(true).WithBucket(BucketName)
            .WithPrefix(id).WithVersions(true));
        var count = 0;

        await foreach (var item in a)
        {
            count++;
            _output.WriteLine(item.Key + " " + item.VersionId + " " + item.LastModified);
        }

        Assert.Equal(2, count);
    }
}
