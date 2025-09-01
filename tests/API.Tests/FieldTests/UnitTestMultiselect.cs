using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestMultiselect
{
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenOptionsAreValid()
    {
        // Arrange
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var multiSelectField = new Multiselect(element, null, false);

        // Act
        var result = multiSelectField.ValidateTemplate();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenOptionsAreInvalid()
    {
        // Arrange
        var element = new Element { Name = "null", ID = null!, Options = null };
        var multiSelectField = new Multiselect(element, null, false);

        // Act
        var result = multiSelectField.ValidateTemplate();

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsValid()
    {
        // Arrange
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var filledElement = new FilledElements { Value = new List<string> { "Option1", "Option2" } };
        var multiSelectField = new Multiselect(element, filledElement, false);

        // Act
        var result = multiSelectField.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsInvalid()
    {
        // Arrange
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var filledElement = new FilledElements { Value = new List<string> { "Option3", "Option4" } };
        var multiSelectField = new Multiselect(element, filledElement, false);

        // Act
        var result = multiSelectField.ValidateFilledElements();

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        // Arrange
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var multiSelectField = new Multiselect(element, null, false);

        // Act
        var result = multiSelectField.ValidateFilledElements();

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsEmpty()
    {
        // Arrange
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" } };
        var filledElement = new FilledElements { Value = new List<string> { "" } };
        var multiSelectField = new Multiselect(element, filledElement, false);

        // Act
        var result = multiSelectField.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenOwnTextIsTrue()
    {
        // Arrange
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, OwnText = true };
        var filledElement = new FilledElements { Value = new List<string> { "Option1" } };
        var multiSelectField = new Multiselect(element, filledElement, false);

        // Act
        var result = multiSelectField.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenOwnTextIsTrueAndFilledElementIsInvalid()
    {
        // Arrange
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, OwnText = true };
        var filledElement = new FilledElements { Value = new List<string> { "Option3" } };
        var multiSelectField = new Multiselect(element, filledElement, false);

        // Act
        var result = multiSelectField.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenOwnTextIsFalseAndFilledElementIsValid()
    {
        // Arrange
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, OwnText = false };
        var filledElement = new FilledElements { Value = new List<string> { "Option2" } };
        var multiSelectField = new Multiselect(element, filledElement, false);

        // Act
        var result = multiSelectField.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenOwnTextIsFalseAndFilledElementIsInvalid()
    {
        // Arrange
        var element = new Element { Name = "Test", ID = "12252", Options = new List<string> { "Option1", "Option2" }, OwnText = false };
        var filledElement = new FilledElements { Value = new List<string> { "Option3" } };
        var multiSelectField = new Multiselect(element, filledElement, false);

        // Act
        var result = multiSelectField.ValidateFilledElements();

        // Assert
        Assert.False(result);
    }
}
