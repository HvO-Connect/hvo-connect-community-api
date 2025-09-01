using API.Validator;
using HVO.Domain;
using Newtonsoft.Json;

namespace API.Tests.ApiValidator;

public class UnitTestTemplateValidator
{
    // Load JSON string from file and assign it to JSON variable
    readonly string JSON = File.ReadAllText("../../../ApiValidator/Data/TemplateValid.json");
    readonly string SmallJSON = File.ReadAllText("../../../ApiValidator/Data/TemplateSmallValid.json");

    [Fact]
    public void ShouldReturnTrue_WhenTemplateModelSmallIsValid()
    {
        var templateModel = JsonConvert.DeserializeObject<TemplateModel>(SmallJSON);
        var templateValidator = new TemplateValidator();
        var result = templateValidator.ValidateTemplateModel(templateModel);
        Assert.True(result);
    }

    [Fact]
    public void ShouldReturnTrue_WhenTemplateModelIsValid()
    {
        var templateModel = JsonConvert.DeserializeObject<TemplateModel>(JSON);
        var templateValidator = new TemplateValidator();
        var result = templateValidator.ValidateTemplateModel(templateModel);
        Assert.True(result);
    }

    [Fact]
    public void ShouldReturnFalse_WhenTemplateModelIsInvalid()
    {
        var templateModel = JsonConvert.DeserializeObject<TemplateModel>(JSON);
        // Change the NameFieldOfProtocol to an invalid value
        templateModel.NameFieldOfProtocol = new List<string> { "test" };
        var templateValidator = new TemplateValidator();
        var result = templateValidator.ValidateTemplateModel(templateModel);
        Assert.False(result);
    }
}
