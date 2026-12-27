using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using HVO.Domain;
using HVO.Domain.Conditions;
using Microsoft.Extensions.DependencyInjection;
using Minio;
using Minio.DataModel.Args;
using Xunit;
using Xunit.Abstractions;
using Action = HVO.Domain.Action;

namespace API.IntegrationTests.TemplateTests;

[Collection("Integration Tests")]
public class TemplateRulesetTests
{
    private readonly IntegrationTestsFixture _fixture;
    private readonly ITestOutputHelper _output;

    public TemplateRulesetTests(IntegrationTestsFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;
    }

    [Fact]
    public async Task Template_With_Ruleset_Persisted_And_Protocol_Respects_MandatoryDeactivatedByRuleset()
    {
        var client = _fixture.AuthenticatedClient;
        var jsonDoc = await IntegrationTestsFixture.GetInfoJsonForClientAsync(client);
        var allGroupIds = IntegrationTestsFixture.GetGroupIdsFromInfoJson(jsonDoc).ToArray();
        var groupIds = allGroupIds.Take(1).ToArray();

        var schema = new Schema
        {
            Name = "Cat1",
            Elements = new List<Element>
            {
                new Element
                {
                    Name = "Trigger",
                    ID = "uid-check-1",
                    Type = "Checkbox",
                    Mandatory = false
                },
                new Element
                {
                    Name = "Target",
                    ID = "uid-field-1",
                    Type = "Text",
                    Mandatory = true,
                    AbleToDeactivateMandatory = true
                }
            }
        };

        var ruleset = new Ruleset
        {
            ID = "ruleset-001",
            TriggerFieldId = "uid-check-1",
            Condition = new RuleCondition { Operator = "equals", Value = "true" },
            Actions = new List<RuleAction>
            {
                new RuleAction { Type = "deactivateMandatory", TargetFieldIds = new List<string> { "uid-field-1" } }
            }
        };

        schema.Ruleset = new List<Ruleset> { ruleset };

        var template = new TemplateModel
        {
            Language = "de-de",
            Name = "TplWithRuleset",
            Description = "desc",
            Schema = new List<Schema> { schema },
            NameFieldOfProtocol = new List<string> { "uid-field-1" },
            Actions = new List<Action>(),
            GroupIds = groupIds
        };

        var postRes = await client.PostAsJsonAsync("/v1.0/template", template);
        postRes.EnsureSuccessStatusCode();
        var id = await postRes.Content.ReadAsStringAsync();

        // The old rule comes back as a condition of the target.
        var got = await client.GetAsync($"/v1.0/template/{id}");
        got.EnsureSuccessStatusCode();
        var content = await got.Content.ReadAsStringAsync();
        var actualOutput = JsonSerializer.Deserialize<TemplateOwner[]>(content, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.Single(actualOutput);
        var loadedTemplate = actualOutput.First().templateModel;
        Assert.NotNull(loadedTemplate);
        Assert.NotNull(loadedTemplate.Schema);
        Assert.Equal(ConditionKeys.CurrentFormat, loadedTemplate.ConditionFormat);
        Assert.Null(loadedTemplate.Schema.First().Ruleset);
        var condition = Assert.Single(loadedTemplate.Schema.First().Elements.Single(e => e.ID == "uid-field-1").MandatoryOffIf!.Conditions);
        Assert.Equal("uid-check-1", condition.FieldId);
        Assert.Equal(ConditionKeys.ValueTrue, condition.Value);

        var protocol = new ProtocolModel
        {
            Id = id,
            version = 0,
            groupIds = groupIds,
            markAsDraft = false,
            date = DateTime.UtcNow,
            State = ProtocolState.NotApproved,
            Schema = new List<FilledSchema>
            {
                new FilledSchema
                {
                    Name = "Cat1",
                    Elements = new List<FilledElements>
                    {
                        new FilledElements
                        {
                            ID = "uid-check-1",
                            Value = new List<string?> { "true" }
                        },
                        new FilledElements
                        {
                            ID = "uid-field-1",
                            Value = new List<string?>(),
                            DeactivateMandatory = false,
                            MandatoryDeactivatedByRuleset = true
                        }
                    }
                }
            }
        };

        // Works because MandatoryDeactivatedByRuleset is true.
        var postProto = await client.PostAsJsonAsync("/v1.0/protocol", protocol);
        var protoContent = await postProto.Content.ReadAsStringAsync();
        if (!postProto.IsSuccessStatusCode)
        {
            _output.WriteLine("Protocol POST failed: " + protoContent);
        }
        postProto.EnsureSuccessStatusCode();
        var protoId = await postProto.Content.ReadAsStringAsync();

        var getProto = await client.GetAsync($"/v1.0/protocol/{protoId}");
        getProto.EnsureSuccessStatusCode();
        var protoJson = await getProto.Content.ReadAsStringAsync();
        var protoOwners = JsonSerializer.Deserialize<ProtocolOwner[]>(protoJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.Single(protoOwners);
        var savedProto = protoOwners.First().ProtocolModel;
        var filled = savedProto.Schema.SelectMany(s => s.Elements).First(e => e.ID == "uid-field-1");
        Assert.True(filled.MandatoryDeactivatedByRuleset == true);
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly (string, string)[] LegacyWarnings =
        [("b", ConversionWarning.YesNoUnansweredChanged), ("a", ConversionWarning.MixedShowHide)];

    private OpenSearch.Client.IOpenSearchClient Os => _fixture.Services.GetRequiredService<OpenSearch.Client.IOpenSearchClient>();

    private static Element Field(string id, string type = "Text") => new()
    {
        ID = id,
        Name = id,
        Type = type,
        Options = type == "YesNo" ? ["{\"Name\":\"Ja\",\"Type\":\"true\"}", "{\"Name\":\"Nein\",\"Type\":\"false\"}"] : null,
    };

    private static TemplateModel NewTemplate(string[] groupIds, string name) => new()
    {
        Language = "de-de",
        Name = name,
        Description = "desc",
        Schema = [new Schema { Name = "Cat1", Elements = [Field("cb", "Checkbox"), Field("yn", "YesNo"), Field("a"), Field("b")] }],
        NameFieldOfProtocol = ["a"],
        Actions = [],
        GroupIds = groupIds,
    };

    private static Ruleset Rule(string trigger, string value, string action, string target) => new()
    {
        ID = $"rule-{trigger}-{value}-{action}-{target}",
        TriggerFieldId = trigger,
        Condition = new RuleCondition { Operator = "equals", Value = value },
        Actions = [new RuleAction { Type = action, TargetFieldIds = [target] }],
    };

    // "a" is shown and hidden (mixedShowHide), "b" depends on "YesNo = No" (yesNoUnansweredChanged).
    private static List<Ruleset> LegacyRules() =>
    [
        Rule("cb", "true", "showField", "a"),
        Rule("yn", "true", "hideField", "a"),
        Rule("yn", "false", "showField", "b"),
    ];

    private static (string, string)[] Warnings(TemplateModel template) =>
        (template.ConversionWarnings ?? []).Select(w => (w.TargetId, w.Code)).ToArray();

    private async Task<string[]> GetGroupIdsAsync(HttpClient client)
    {
        var jsonDoc = await IntegrationTestsFixture.GetInfoJsonForClientAsync(client);
        return IntegrationTestsFixture.GetGroupIdsFromInfoJson(jsonDoc).Take(1).ToArray();
    }

    private async Task<string> PostAsync(HttpClient client, TemplateModel template)
    {
        var res = await client.PostAsJsonAsync("/v1.0/template", template);
        Assert.True(res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());
        await Os.Indices.RefreshAsync("templates");
        return await res.Content.ReadAsStringAsync();
    }

    private async Task<HttpResponseMessage> PutAsync(HttpClient client, string id, TemplateModel template)
    {
        var res = await client.PutAsJsonAsync($"/v1.0/template/{id}", template);
        await Os.Indices.RefreshAsync("templates");
        return res;
    }

    private async Task<TemplateModel> GetAsync(HttpClient client, string id)
    {
        var res = await client.GetAsync($"/v1.0/template/{id}");
        res.EnsureSuccessStatusCode();
        var owners = JsonSerializer.Deserialize<TemplateOwner[]>(await res.Content.ReadAsStringAsync(), JsonOptions)!;
        return Assert.Single(owners).templateModel;
    }

    // The document as stored in OpenSearch, without the response conversion.
    private async Task<TemplateOwner> GetStoredAsync(string id)
    {
        var res = await Os.GetAsync<TemplateOwner>(id, g => g.Index("templates"));
        Assert.True(res.Found);
        return res.Source;
    }

    // A version as stored in MinIO.
    private async Task<TemplateOwner> GetStoredVersionAsync(string id, int version)
    {
        var minio = _fixture.Services.GetRequiredService<IMinioClient>();
        using var buffer = new MemoryStream();
        await minio.GetObjectAsync(new GetObjectArgs().WithBucket("templates").WithObject($"{id}/v{version}")
            .WithCallbackStream(stream => stream.CopyTo(buffer)));
        return JsonSerializer.Deserialize<TemplateOwner>(buffer.ToArray())!;
    }

    // Creates a template and replaces the stored document with an old one that still has rules.
    private async Task<string> CreateLegacyTemplateAsync(HttpClient client, string[] groupIds, bool predefined = false)
    {
        var id = await PostAsync(client, NewTemplate(groupIds, "Legacy"));

        var stored = await GetStoredAsync(id);
        stored.templateModel = NewTemplate(groupIds, "Legacy");
        stored.templateModel.Schema[0].Ruleset = LegacyRules();
        if (predefined)
        {
            var reference = new PredefinedTemplateReference { Id = "library-legacy", Version = 1 };
            stored.isPredefined = stored.templateModel.IsPredefined = true;
            stored.editInExpertMode = stored.templateModel.EditInExpertMode = false;
            stored.predefined = stored.templateModel.Predefined = reference;
        }

        var res = await Os.IndexAsync(stored, i => i.Index("templates").Id(id).Refresh(OpenSearch.Net.Refresh.WaitFor));
        Assert.True(res.IsValid, res.DebugInformation);
        return id;
    }

    [Fact]
    public async Task LegacyTemplate_Warnings_AreStored_UntilMarkedAsDone()
    {
        var client = _fixture.AuthenticatedClient;
        var groupIds = await GetGroupIdsAsync(client);
        var id = await CreateLegacyTemplateAsync(client, groupIds);

        // Calculated from the stored old rules.
        var loaded = await GetAsync(client, id);
        Assert.Equal(LegacyWarnings, Warnings(loaded));
        Assert.All(loaded.Schema, s => Assert.Null(s.Ruleset));

        // Saved with open warnings: from now on they are stored and the rules are gone.
        (await PutAsync(client, id, loaded)).EnsureSuccessStatusCode();
        var stored = await GetStoredAsync(id);
        Assert.All(stored.templateModel.Schema, s => Assert.Null(s.Ruleset));
        Assert.Equal(LegacyWarnings, Warnings(stored.templateModel));
        Assert.Equal(LegacyWarnings, Warnings((await GetStoredVersionAsync(id, 1)).templateModel));
        loaded = await GetAsync(client, id);
        Assert.Equal(LegacyWarnings, Warnings(loaded));

        // "b" marked as done.
        loaded.ConversionWarnings = loaded.ConversionWarnings!.Where(w => w.TargetId == "a").ToList();
        (await PutAsync(client, id, loaded)).EnsureSuccessStatusCode();
        loaded = await GetAsync(client, id);
        Assert.Equal(new[] { ("a", ConversionWarning.MixedShowHide) }, Warnings(loaded));

        // Older app without this field: nothing changes.
        loaded.ConversionWarnings = null;
        (await PutAsync(client, id, loaded)).EnsureSuccessStatusCode();
        loaded = await GetAsync(client, id);
        Assert.Equal(new[] { ("a", ConversionWarning.MixedShowHide) }, Warnings(loaded));

        // A warning cannot be added again, and unknown warnings are ignored.
        loaded.ConversionWarnings =
        [
            new ConversionWarning { TargetId = "a", Code = ConversionWarning.MixedShowHide },
            new ConversionWarning { TargetId = "b", Code = ConversionWarning.YesNoUnansweredChanged },
            new ConversionWarning { TargetId = "cb", Code = ConversionWarning.CycleRemoved },
        ];
        (await PutAsync(client, id, loaded)).EnsureSuccessStatusCode();
        loaded = await GetAsync(client, id);
        Assert.Equal(new[] { ("a", ConversionWarning.MixedShowHide) }, Warnings(loaded));

        // All done.
        loaded.ConversionWarnings = [];
        (await PutAsync(client, id, loaded)).EnsureSuccessStatusCode();
        Assert.Null((await GetAsync(client, id)).ConversionWarnings);
        Assert.Empty((await GetStoredAsync(id)).templateModel.ConversionWarnings!); // Empty, so that the update removes them
    }

    [Fact]
    public async Task LegacyTemplate_DeletedField_LosesItsWarnings()
    {
        var client = _fixture.AuthenticatedClient;
        var groupIds = await GetGroupIdsAsync(client);
        var id = await CreateLegacyTemplateAsync(client, groupIds);

        var loaded = await GetAsync(client, id);
        loaded.Schema[0].Elements.RemoveAll(e => e.ID == "b");
        (await PutAsync(client, id, loaded)).EnsureSuccessStatusCode();

        Assert.Equal(new[] { ("a", ConversionWarning.MixedShowHide) }, Warnings(await GetAsync(client, id)));
    }

    [Fact]
    public async Task Post_IgnoresWarningsOfTheClient_AndStoresThoseOfLegacyRules()
    {
        var client = _fixture.AuthenticatedClient;
        var groupIds = await GetGroupIdsAsync(client);

        var withWarnings = NewTemplate(groupIds, "ClientWarnings");
        withWarnings.ConversionWarnings = [new ConversionWarning { TargetId = "a", Code = ConversionWarning.MixedShowHide }];
        var id = await PostAsync(client, withWarnings);
        Assert.Null((await GetStoredAsync(id)).templateModel.ConversionWarnings);
        Assert.Null((await GetAsync(client, id)).ConversionWarnings);

        // For example an imported old export: converted when it is created, its warnings are stored.
        var withRules = NewTemplate(groupIds, "ImportedLegacy");
        withRules.Schema[0].Ruleset = LegacyRules();
        id = await PostAsync(client, withRules);
        var stored = await GetStoredAsync(id);
        Assert.All(stored.templateModel.Schema, s => Assert.Null(s.Ruleset));
        Assert.Equal(LegacyWarnings, Warnings(stored.templateModel));
        Assert.Equal(LegacyWarnings, Warnings(await GetAsync(client, id)));
    }

    [Fact]
    public async Task LockedLibraryTemplate_WithLegacyRules_WarningsCanBeMarkedAsDone()
    {
        var client = _fixture.AuthenticatedClient;
        var groupIds = await GetGroupIdsAsync(client);
        var id = await CreateLegacyTemplateAsync(client, groupIds, predefined: true);

        var loaded = await GetAsync(client, id);
        Assert.True(loaded.IsPredefined);
        Assert.False(loaded.EditInExpertMode);
        Assert.Equal(LegacyWarnings, Warnings(loaded));

        // Same template as loaded, only the warnings are done.
        loaded.ConversionWarnings = [];
        var res = await PutAsync(client, id, loaded);
        Assert.True(res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());
        Assert.Null((await GetAsync(client, id)).ConversionWarnings);

        // Still locked, other changes need the expert mode.
        loaded = await GetAsync(client, id);
        loaded.Schema[0].Elements.Single(e => e.ID == "a").Name = "changed";
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(client, id, loaded)).StatusCode);
    }
}
