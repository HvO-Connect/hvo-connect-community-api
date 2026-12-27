using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestMultipleUser
{
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenOptionsAreValid()
    {
        var element = new Element { Name = "Test", ID = "12252" };
        var multipleUserField = new MultipleUser(element, null, false);

        var result = multipleUserField.ValidateTemplate();

        Assert.True(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenOptionsAreInvalid()
    {
        var element = new Element { Name = "null", ID = null!, Options = null };
        var multipleUserField = new MultipleUser(element, null, false);

        var result = multipleUserField.ValidateTemplate();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsValid()
    {
        var element = new Element { Name = "Test", ID = "12252", };
        var filledElement = new FilledElements { Value = new List<string> { "Option1", "Option2" } };
        var multipleUserField = new MultipleUser(element, filledElement, false);

        var result = multipleUserField.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsInvalid()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var filledElement = new FilledElements { Value = new List<string> { "Option3", "Option4" } };
        var multipleUserField = new MultipleUser(element, filledElement, false);

        var result = multipleUserField.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var multipleUserField = new MultipleUser(element, null, false);

        var result = multipleUserField.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsEmpty()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var filledElement = new FilledElements { Value = new List<string> { "" } };
        var multipleUserField = new MultipleUser(element, filledElement, false);

        var result = multipleUserField.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenOwnTextIsTrue()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, OwnText = true };
        var filledElement = new FilledElements { Value = new List<string> { "Option1" } };
        var multipleUserField = new MultipleUser(element, filledElement, false);

        var result = multipleUserField.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenOwnTextIsTrueAndFilledElementIsInvalid()
    {
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, OwnText = true };
        var filledElement = new FilledElements { Value = new List<string> { "Option3" } };
        var multipleUserField = new MultipleUser(element, filledElement, false);

        var result = multipleUserField.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenMendatoryTrueAndValueisEmty()
    {
        var element = new Element { Name = "Test", ID = "12252", Mandatory = true };
        var filledElement = new FilledElements { Value = new List<string> { "" } };
        var multipleUserField = new MultipleUser(element, filledElement, false);

        var result = multipleUserField.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenMendatoryFalseAndValueisEmty()
    {
        var element = new Element { Name = "Test", ID = "12252", Mandatory = false };
        var filledElement = new FilledElements { Value = new List<string> { "" } };
        var multipleUserField = new MultipleUser(element, filledElement, false);

        var result = multipleUserField.ValidateFilledElements();

        Assert.True(result);
    }
}
