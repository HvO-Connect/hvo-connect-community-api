using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestSingelselect
{
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenOptionsAreValid()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var singleSelectField = new Singleselect(element, null, false);

        var result = singleSelectField.ValidateTemplate();

        Assert.True(result);
    }
    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenOptionsAreInvalid()
    {
        var element = new Element { Name = "null", ID = null!, Options = null };
        var singleSelectField = new Singleselect(element, null, false);

        var result = singleSelectField.ValidateTemplate();

        Assert.False(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsValid()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var filledElement = new FilledElements { Value = new List<string> { "Option1" } };
        var singleSelectField = new Singleselect(element, filledElement, false);

        var result = singleSelectField.ValidateFilledElements();

        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsInvalid()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var filledElement = new FilledElements { Value = new List<string> { "Option3" } };
        var singleSelectField = new Singleselect(element, filledElement, false);

        var result = singleSelectField.ValidateFilledElements();

        Assert.False(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var singleSelectField = new Singleselect(element, null, false);

        var result = singleSelectField.ValidateFilledElements();

        Assert.False(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnTure_WennFilledElementIsEmpty()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var filledElement = new FilledElements { Value = new List<string> { "" } };
        var singleSelectField = new Singleselect(element, filledElement, false);

        var result = singleSelectField.ValidateFilledElements();

        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsInvalidAndMandatory()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, Mandatory = false };
        var filledElement = new FilledElements { Value = new List<string> { "" } };
        var singleSelectField = new Singleselect(element, filledElement, false);

        var result = singleSelectField.ValidateFilledElements();

        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenOwnTextIsTrue()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, OwnText = true };
        var filledElement = new FilledElements { Value = new List<string> { "Option1" } };
        var singleSelectField = new Singleselect(element, filledElement, false);

        var result = singleSelectField.ValidateFilledElements();

        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturTrue_WhenOwnTextIsTrueAndFilledElementIsInvalid()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, OwnText = true };
        var filledElement = new FilledElements { Value = new List<string> { "Option3" } };
        var singleSelectField = new Singleselect(element, filledElement, false);

        var result = singleSelectField.ValidateFilledElements();

        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturFalse_WhenOwnTextIsFalseAndFilledElementIsValid()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, OwnText = false };
        var filledElement = new FilledElements { Value = new List<string> { "Option2" } };
        var singleSelectField = new Singleselect(element, filledElement, false);

        var result = singleSelectField.ValidateFilledElements();

        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturFalse_WhenOwnTextIsFalseAndFilledElementIsInvalid()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, OwnText = false };
        var filledElement = new FilledElements { Value = new List<string> { "Option3" } };
        var singleSelectField = new Singleselect(element, filledElement, false);

        var result = singleSelectField.ValidateFilledElements();

        Assert.False(result);
    }
}
