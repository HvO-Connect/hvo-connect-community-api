using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestSingelselect
{
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenOptionsAreValid()
    {
        // Arrange
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var singleSelectField = new Singleselect(element, null, false);

        // Act
        var result = singleSelectField.ValidateTemplate();

        // Assert
        Assert.True(result);
    }
    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenOptionsAreInvalid()
    {
        // Arrange
        var element = new Element { Name = "null", ID = null!, Options = null };
        var singleSelectField = new Singleselect(element, null, false);

        // Act
        var result = singleSelectField.ValidateTemplate();

        // Assert
        Assert.False(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsValid()
    {
        // Arrange
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var filledElement = new FilledElements { Value = new List<string> { "Option1" } };
        var singleSelectField = new Singleselect(element, filledElement, false);

        // Act
        var result = singleSelectField.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsInvalid()
    {
        // Arrange
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var filledElement = new FilledElements { Value = new List<string> { "Option3" } };
        var singleSelectField = new Singleselect(element, filledElement, false);

        // Act
        var result = singleSelectField.ValidateFilledElements();

        // Assert
        Assert.False(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        // Arrange
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var singleSelectField = new Singleselect(element, null, false);

        // Act
        var result = singleSelectField.ValidateFilledElements();

        // Assert
        Assert.False(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnTure_WennFilledElementIsEmpty()
    {
        // Arrange
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var filledElement = new FilledElements { Value = new List<string> { "" } };
        var singleSelectField = new Singleselect(element, filledElement, false);

        // Act
        var result = singleSelectField.ValidateFilledElements();

        // Assert

        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsInvalidAndMandatory()
    {
        // Arrange
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, Mandatory = false };
        var filledElement = new FilledElements { Value = new List<string> { "" } };
        var singleSelectField = new Singleselect(element, filledElement, false);

        // Act
        var result = singleSelectField.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }
    //Check OwnText
    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenOwnTextIsTrue()
    {
        // Arrange
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, OwnText = true };
        var filledElement = new FilledElements { Value = new List<string> { "Option1" } };
        var singleSelectField = new Singleselect(element, filledElement, false);

        // Act
        var result = singleSelectField.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturTrue_WhenOwnTextIsTrueAndFilledElementIsInvalid()
    {
        // Arrange
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, OwnText = true };
        var filledElement = new FilledElements { Value = new List<string> { "Option3" } };
        var singleSelectField = new Singleselect(element, filledElement, false);

        // Act
        var result = singleSelectField.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturFalse_WhenOwnTextIsFalseAndFilledElementIsValid()
    {
        // Arrange
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, OwnText = false };
        var filledElement = new FilledElements { Value = new List<string> { "Option2" } };
        var singleSelectField = new Singleselect(element, filledElement, false);

        // Act
        var result = singleSelectField.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturFalse_WhenOwnTextIsFalseAndFilledElementIsInvalid()
    {
        // Arrange
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, OwnText = false };
        var filledElement = new FilledElements { Value = new List<string> { "Option3" } };
        var singleSelectField = new Singleselect(element, filledElement, false);

        // Act
        var result = singleSelectField.ValidateFilledElements();

        // Assert
        Assert.False(result);
    }
}
