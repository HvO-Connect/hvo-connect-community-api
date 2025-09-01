using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestCheckbox
{
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenElementNameIsNotNullOrWhiteSpaceAndOptionsIsNull()
    {
        // Arrange
        var element = new Element { Name = "Test", Options = null };
        var checkbox = new Checkbox(element, null, null);

        // Act
        var result = checkbox.ValidateTemplate();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenElementNameIsNullOrWhiteSpace()
    {
        // Arrange
        var element = new Element { Name = " ", Options = null };
        var checkbox = new Checkbox(element, null, null);

        // Act
        var result = checkbox.ValidateTemplate();

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        // Arrange
        var element = new Element { Name = "Test" };
        var checkbox = new Checkbox(element, null, null);

        // Act
        var result = checkbox.ValidateFilledElements();

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementValueCountIsGreaterThanOne()
    {
        // Arrange
        var element = new Element { Name = "Test" };
        var filledElement = new FilledElements { Value = new List<string> { "true", "false" } };
        var checkbox = new Checkbox(element, filledElement, null);

        // Act
        var result = checkbox.ValidateFilledElements();

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementValueIsValidBoolean()
    {
        // Arrange
        var element = new Element { Name = "Test" };
        var filledElement = new FilledElements { Value = new List<string> { "true" } };
        var checkbox = new Checkbox(element, filledElement, null);

        // Act
        var result = checkbox.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }
}
