using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestProcessNumber
{
    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenElementNameIsNullOrWhiteSpace()
    {
        // Arrange
        var element = new Element { Name = " " };
        var processNumberField = new ProcessNumber(element, null, null);

        // Act
        var result = processNumberField.ValidateTemplate();

        // Assert
        Assert.False(result);
    }
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenElementNameIsNotNullOrWhiteSpace()
    {
        // Arrange
        var element = new Element { Name = "TestName" };
        var processNumberField = new ProcessNumber(element, null, null);

        // Act
        var result = processNumberField.ValidateTemplate();

        // Assert
        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        // Arrange
        var element = new Element { Name = "TestName" };
        var processNumberField = new ProcessNumber(element, null, null);

        // Act
        var result = processNumberField.ValidateFilledElements();

        // Assert
        Assert.False(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsValid()
    {
        // Arrange
        var element = new Element { Name = "TestName" };
        var filledElements = new FilledElements { Value = new List<string> { "ValidValue" } };
        var processNumberField = new ProcessNumber(element, filledElements, null);

        // Act
        var result = processNumberField.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhennFilledElementIsValidWithRegex()
    {
        // Arrange
        var element = new Element { Name = "TestName", Regex = "^[0-9]*$" };
        var filledElements = new FilledElements { Value = new List<string> { "123456" } };
        var processNumberField = new ProcessNumber(element, filledElements, null);

        // Act
        var result = processNumberField.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsInvalid()
    {
        // Arrange
        var element = new Element { Name = "TestName", Regex = "^[0-9]*$" };
        var filledElements = new FilledElements { Value = new List<string> { "InvalidValue" } };
        var processNumberField = new ProcessNumber(element, filledElements, null);

        // Act
        var result = processNumberField.ValidateFilledElements();

        // Assert
        Assert.False(result);
    }

}
