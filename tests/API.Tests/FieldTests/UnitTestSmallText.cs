using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestSmallText
{
    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenElementNameIsNullOrWhiteSpace()
    {
        var element = new Element { Name = " " };
        var textField = new SmallText(element, null, null);

        var result = textField.ValidateTemplate();

        Assert.False(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenElementNameIsNotNullOrWhiteSpace()
    {
        var element = new Element { Name = "TestName" };
        var textField = new SmallText(element, null, null);

        var result = textField.ValidateTemplate();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        var element = new Element { Name = "TestName" };
        var textField = new SmallText(element, null, null);

        var result = textField.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsValid()
    {
        var element = new Element { Name = "TestName" };
        var filledElements = new FilledElements { Value = new List<string> { "ValidValue" } };
        var textField = new SmallText(element, filledElements, null);

        var result = textField.ValidateFilledElements();

        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsNull()
    {
        var element = new Element { Name = "TestName" };
        var filledElements = new FilledElements { Value = new List<string> { "" } };
        var textField = new SmallText(element, filledElements, null);

        var result = textField.ValidateFilledElements();

        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNullAndMendetory()
    {
        var element = new Element { Name = "TestName", Mandatory = true };
        var filledElements = new FilledElements { Value = new List<string> { " " } };
        var textField = new SmallText(element, filledElements, null);

        var result = textField.ValidateFilledElements();

        Assert.False(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhennFilledElementIsValidateByRegex()
    {
        var element = new Element { Name = "TestName", Regex = "^[a-zA-Z0-9]*$" };
        var filledElements = new FilledElements { Value = new List<string> { "ValidValue" } };
        var textField = new SmallText(element, filledElements, null);

        var result = textField.ValidateFilledElements();

        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNotValidateByRegex()
    {
        var element = new Element { Name = "TestName", Regex = "^[a-zA-Z0-9]*$" };
        var filledElements = new FilledElements { Value = new List<string> { "Invalid Value" } };
        var textField = new SmallText(element, filledElements, null);

        var result = textField.ValidateFilledElements();

        Assert.False(result);
    }
}
