using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestMultiselect
{
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenOptionsAreValid()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var multiSelectField = new Multiselect(element, null, false);

        var result = multiSelectField.ValidateTemplate();

        Assert.True(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenOptionsAreInvalid()
    {
        var element = new Element { Name = "null", ID = null!, Options = null };
        var multiSelectField = new Multiselect(element, null, false);

        var result = multiSelectField.ValidateTemplate();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsValid()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var filledElement = new FilledElements { Value = new List<string> { "Option1", "Option2" } };
        var multiSelectField = new Multiselect(element, filledElement, false);

        var result = multiSelectField.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsInvalid()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var filledElement = new FilledElements { Value = new List<string> { "Option3", "Option4" } };
        var multiSelectField = new Multiselect(element, filledElement, false);

        var result = multiSelectField.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var multiSelectField = new Multiselect(element, null, false);

        var result = multiSelectField.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsEmpty()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var filledElement = new FilledElements { Value = new List<string> { "" } };
        var multiSelectField = new Multiselect(element, filledElement, false);

        var result = multiSelectField.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenOwnTextIsTrue()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, OwnText = true };
        var filledElement = new FilledElements { Value = new List<string> { "Option1" } };
        var multiSelectField = new Multiselect(element, filledElement, false);

        var result = multiSelectField.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenOwnTextIsTrueAndFilledElementIsInvalid()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, OwnText = true };
        var filledElement = new FilledElements { Value = new List<string> { "Option3" } };
        var multiSelectField = new Multiselect(element, filledElement, false);

        var result = multiSelectField.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenOwnTextIsFalseAndFilledElementIsValid()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, OwnText = false };
        var filledElement = new FilledElements { Value = new List<string> { "Option2" } };
        var multiSelectField = new Multiselect(element, filledElement, false);

        var result = multiSelectField.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenOwnTextIsFalseAndFilledElementIsInvalid()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, OwnText = false };
        var filledElement = new FilledElements { Value = new List<string> { "Option3" } };
        var multiSelectField = new Multiselect(element, filledElement, false);

        var result = multiSelectField.ValidateFilledElements();

        Assert.False(result);
    }
}
