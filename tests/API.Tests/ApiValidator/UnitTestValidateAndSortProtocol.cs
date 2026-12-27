using API.Validator;
using HVO.Domain;
using Newtonsoft.Json;

namespace API.Tests.ApiValidator;

public class UnitTestValidateAndSortProtocol
{
    private readonly string _protocolValidJson = File.ReadAllText("../../../ApiValidator/Data/ProtocolValid.json");
    private readonly string _templateValidJson = File.ReadAllText("../../../ApiValidator/Data/TemplateValid.json");
    private readonly string _protocolValidUnsortedJson = File.ReadAllText("../../../ApiValidator/Data/ProtocolValidUnsorted.json");

    private readonly string _templateSmallValidJson = File.ReadAllText("../../../ApiValidator/Data/TemplateSmallValid.json");
    private readonly string _protocolSmallValidJson = File.ReadAllText("../../../ApiValidator/Data/ProtocolSmallValid.json");
    private readonly string _protocolSmallValidUnsortedJson = File.ReadAllText("../../../ApiValidator/Data/ProtocolSmallValidUnsorted.json");

    private readonly string _protocolValidAllOneShemaJson = File.ReadAllText("../../../ApiValidator/Data/ProtocolValidAllOneShema.json");
    private readonly string _templateValidAllOneShemaJson = File.ReadAllText("../../../ApiValidator/Data/TemplateValidAllOneShema.json");

    [Fact]
    public void ShouldReturnTrue_WhenProtocolModelSmallIsValid()
    {
        var templateModel = JsonConvert.DeserializeObject<TemplateModel>(_templateSmallValidJson);
        var protocolModel = JsonConvert.DeserializeObject<ProtocolModel>(_protocolSmallValidJson);
        var result = ValidateAndSortProtocol.ValidateAndSortProtocolModel(protocolModel, templateModel);
        Assert.True(result);
    }

    [Fact]
    public void ShouldReturnTrue_WhenProtocolModelIsValid()
    {
        var templateModel = JsonConvert.DeserializeObject<TemplateModel>(_templateValidJson);
        var protocolModel = JsonConvert.DeserializeObject<ProtocolModel>(_protocolValidJson);
        var result = ValidateAndSortProtocol.ValidateAndSortProtocolModel(protocolModel, templateModel);
        Assert.True(result);
    }

    [Fact]
    public void TestSortProtocoll()
    {
        var templateModel = JsonConvert.DeserializeObject<TemplateModel>(_templateValidJson);
        var protocolModel = JsonConvert.DeserializeObject<ProtocolModel>(_protocolValidJson);
        var protocolModelUnsorted = JsonConvert.DeserializeObject<ProtocolModel>(_protocolValidUnsortedJson);
        var templateModelSmall = JsonConvert.DeserializeObject<TemplateModel>(_templateSmallValidJson);
        var protocolModelSmall = JsonConvert.DeserializeObject<ProtocolModel>(_protocolSmallValidJson);
        var protocolModelSmallUnsorted = JsonConvert.DeserializeObject<ProtocolModel>(_protocolSmallValidUnsortedJson);
        if (templateModel is null || protocolModel is null || protocolModelUnsorted is null || templateModelSmall is null || protocolModelSmall is null || protocolModelSmallUnsorted is null)
        {
            Assert.False(true);
        }
        var resultSmall = ValidateAndSortProtocol.SortProtocolModel(protocolModelSmallUnsorted, templateModelSmall);
        var resultSmallJson = JsonConvert.SerializeObject(resultSmall);
        protocolModelSmall.NameFieldOfProtocol = new List<string> { "Test" };
        protocolModelSmall.templateName = "testcase01";
        var protocolModelSmallJson = JsonConvert.SerializeObject(protocolModelSmall);
        Assert.Equal(protocolModelSmallJson, resultSmallJson);

        var result = ValidateAndSortProtocol.SortProtocolModel(protocolModelUnsorted, templateModel);
        var resultJson = JsonConvert.SerializeObject(result);
        protocolModel.NameFieldOfProtocol = new List<string> { "Test", "Test" };
        protocolModel.templateName = "testcase01";
        var protocolModelJson = JsonConvert.SerializeObject(protocolModel);
        Assert.Equal(protocolModelJson, resultJson);
    }

    [Fact]
    public void SortProtocolModel_ShouldFormatDateAndTimeNameFields_InsteadOfRawIsoValue()
    {
        // Date and time must be readable, like in the PDF.
        var templateModel = new TemplateModel
        {
            Language = "de-de",
            Name = "namefield-format-test",
            NameFieldOfProtocol = new List<string> { "uid-date_1", "uid-time_1" },
            Description = "",
            GroupIds = new List<string>(),
            Schema = new List<Schema>
            {
                new()
                {
                    Name = "Daten1",
                    Elements = new List<Element>
                    {
                        new() { Name = "Datum", ID = "uid-date_1", Type = "Date" },
                        new() { Name = "Uhrzeit", ID = "uid-time_1", Type = "Time" },
                    }
                }
            }
        };

        var protocolModel = new ProtocolModel
        {
            Id = "namefield-format-test",
            Schema = new List<FilledSchema>
            {
                new()
                {
                    Name = "Daten1",
                    Elements = new List<FilledElements>
                    {
                        new() { ID = "uid-date_1", Value = new List<string?> { "2026-02-07" } },
                        new() { ID = "uid-time_1", Value = new List<string?> { "14:32" } },
                    }
                }
            }
        };

        var result = ValidateAndSortProtocol.SortProtocolModel(protocolModel, templateModel);

        Assert.Equal(new List<string> { "07.02.2026", "14:32" }, result.NameFieldOfProtocol);
    }

    [Fact]
    public void TestNullReferences()
    {
        var templateModel = JsonConvert.DeserializeObject<TemplateModel>(_templateValidAllOneShemaJson);
        var protocolModel = JsonConvert.DeserializeObject<ProtocolModel>(_protocolValidAllOneShemaJson);
        if (templateModel is null || protocolModel is null)
        {
            Assert.False(true);
        }
        for (var i = 0; i < protocolModel.Schema[0].Elements.Count; i++)
        {
            templateModel.Schema[0].Elements[i].Mandatory = true;
            protocolModel.Schema[0].Elements[i].Value = [];
        }
        var result = ValidateAndSortProtocol.ValidateAndSortProtocolModel(protocolModel, templateModel);
        Assert.False(result);
        protocolModel.markAsDraft = true;
        result = ValidateAndSortProtocol.ValidateAndSortProtocolModel(protocolModel, templateModel);
        Assert.True(result);
        protocolModel.markAsDraft = false;

        foreach (var t in templateModel.Schema[0].Elements)
        {
            t.AbleToDeactivateMandatory = true;
        }
        result = ValidateAndSortProtocol.ValidateAndSortProtocolModel(protocolModel, templateModel);
        Assert.False(result);
        foreach (var t in protocolModel.Schema[0].Elements)
        {
            t.DeactivateMandatory = true;
        }
        result = ValidateAndSortProtocol.ValidateAndSortProtocolModel(protocolModel, templateModel);
        Assert.True(result);
    }
}
