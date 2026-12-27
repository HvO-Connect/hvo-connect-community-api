using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestProcessNumber
{
    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenElementNameIsNullOrWhiteSpace()
    {
        var element = new Element { Name = " " };
        var processNumberField = new ProcessNumber(element, null, null);

        var result = processNumberField.ValidateTemplate();

        Assert.False(result);
    }
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenElementNameIsNotNullOrWhiteSpace()
    {
        var element = new Element { Name = "TestName" };
        var processNumberField = new ProcessNumber(element, null, null);

        var result = processNumberField.ValidateTemplate();

        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        var element = new Element { Name = "TestName" };
        var processNumberField = new ProcessNumber(element, null, null);

        var result = processNumberField.ValidateFilledElements();

        Assert.False(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsValid()
    {
        var element = new Element { Name = "TestName" };
        var filledElements = new FilledElements { Value = new List<string> { "ValidValue" } };
        var processNumberField = new ProcessNumber(element, filledElements, null);

        var result = processNumberField.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhennFilledElementIsValidWithRegex()
    {
        var element = new Element { Name = "TestName", Regex = "^[0-9]*$" };
        var filledElements = new FilledElements { Value = new List<string> { "123456" } };
        var processNumberField = new ProcessNumber(element, filledElements, null);

        var result = processNumberField.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsInvalid()
    {
        var element = new Element { Name = "TestName", Regex = "^[0-9]*$" };
        var filledElements = new FilledElements { Value = new List<string> { "InvalidValue" } };
        var processNumberField = new ProcessNumber(element, filledElements, null);

        var result = processNumberField.ValidateFilledElements();

        Assert.False(result);
    }

}
