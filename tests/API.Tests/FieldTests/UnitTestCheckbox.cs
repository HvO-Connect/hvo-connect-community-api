using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestCheckbox
{
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenElementNameIsNotNullOrWhiteSpaceAndOptionsIsNull()
    {
        var element = new Element { Name = "Test", Options = null };
        var checkbox = new Checkbox(element, null, null);

        var result = checkbox.ValidateTemplate();

        Assert.True(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenElementNameIsNullOrWhiteSpace()
    {
        var element = new Element { Name = " ", Options = null };
        var checkbox = new Checkbox(element, null, null);

        var result = checkbox.ValidateTemplate();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        var element = new Element { Name = "Test" };
        var checkbox = new Checkbox(element, null, null);

        var result = checkbox.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementValueCountIsGreaterThanOne()
    {
        var element = new Element { Name = "Test" };
        var filledElement = new FilledElements { Value = new List<string> { "true", "false" } };
        var checkbox = new Checkbox(element, filledElement, null);

        var result = checkbox.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementValueIsValidBoolean()
    {
        var element = new Element { Name = "Test" };
        var filledElement = new FilledElements { Value = new List<string> { "true" } };
        var checkbox = new Checkbox(element, filledElement, null);

        var result = checkbox.ValidateFilledElements();

        Assert.True(result);
    }
}
