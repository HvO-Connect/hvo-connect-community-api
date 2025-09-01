using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestSmallText
{
    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenElementNameIsNullOrWhiteSpace()
    {
        // Arrange
        var element = new Element { Name = " " };
        var textField = new SmallText(element, null, null);

        // Act
        var result = textField.ValidateTemplate();

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenElementNameIsNotNullOrWhiteSpace()
    {
        // Arrange
        var element = new Element { Name = "TestName" };
        var textField = new SmallText(element, null, null);

        // Act
        var result = textField.ValidateTemplate();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        // Arrange
        var element = new Element { Name = "TestName" };
        var textField = new SmallText(element, null, null);

        // Act
        var result = textField.ValidateFilledElements();

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsValid()
    {
        // Arrange
        var element = new Element { Name = "TestName" };
        var filledElements = new FilledElements { Value = new List<string> { "ValidValue" } };
        var textField = new SmallText(element, filledElements, null);

        // Act
        var result = textField.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsNull()
    {
        // Arrange
        var element = new Element { Name = "TestName" };
        var filledElements = new FilledElements { Value = new List<string> { "" } };
        var textField = new SmallText(element, filledElements, null);

        // Act
        var result = textField.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNullAndMendetory()
    {
        // Arrange
        var element = new Element { Name = "TestName", Mandatory = true };
        var filledElements = new FilledElements { Value = new List<string> { " " } };
        var textField = new SmallText(element, filledElements, null);

        // Act
        var result = textField.ValidateFilledElements();

        // Assert
        Assert.False(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhennFilledElementIsValidateByRegex()
    {
        // Arrange
        var element = new Element { Name = "TestName", Regex = "^[a-zA-Z0-9]*$" };
        var filledElements = new FilledElements { Value = new List<string> { "ValidValue" } };
        var textField = new SmallText(element, filledElements, null);

        // Act
        var result = textField.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNotValidateByRegex()
    {
        // Arrange
        var element = new Element { Name = "TestName", Regex = "^[a-zA-Z0-9]*$" };
        var filledElements = new FilledElements { Value = new List<string> { "Invalid Value" } };
        var textField = new SmallText(element, filledElements, null);

        // Act
        var result = textField.ValidateFilledElements();

        // Assert
        Assert.False(result);
    }
}
