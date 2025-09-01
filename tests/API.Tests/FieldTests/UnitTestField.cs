using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestField
{
    [Fact]
    public void ValidateByRegex_ShouldReturnTrue_WhenValueMatchesRegex()
    {
        // Arrange
        var element = new Element { Regex = @"^\d{5}$" }; // Regex for a 5-digit number
        var addressField = new Address(element, null, false);

        // Act
        var result = addressField.ValidateByRegex("12345");

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ValidateByRegex_ShouldReturnFalse_WhenValueDoesNotMatchRegex()
    {
        // Arrange
        var element = new Element { Regex = @"^\d{5}$" }; // Regex for a 5-digit number
        var addressField = new Address(element, null, false);

        // Act
        var result = addressField.ValidateByRegex("ABCDE");

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void CheckMandeatory_ShouldReturnTrue_WhenElementIsMandatory()
    {
        // Arrange
        var element = new Element { Mandatory = true };
        var addressField = new Address(element, null, false);

        // Act
        var result = addressField.CheckMandeatory();

        // Assert
        Assert.True(result);
    }
    [Fact]
    public void CheckMandeatory_ShouldReturnTrue_WhenElementIsMandatoryButDraft()
    {
        // Arrange
        var element = new Element { Mandatory = true };
        var addressField = new Address(element, null, true);

        // Act
        var result = addressField.CheckMandeatory();

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void CheckMandeatory_ShouldReturnFalse_WhenElementIsNotMandatory()
    {
        // Arrange
        var element = new Element { Mandatory = false };
        var addressField = new Address(element, null, false);

        // Act
        var result = addressField.CheckMandeatory();

        // Assert
        Assert.False(result);
    }
    [Fact]
    public void CheckMandeatory_ShouldReturnFalse_WhenElementIsNotMandatoryButDraft()
    {
        // Arrange
        var element = new Element { Mandatory = false };
        var addressField = new Address(element, null, true);

        // Act
        var result = addressField.CheckMandeatory();

        // Assert
        Assert.False(result);
    }
    [Fact]
    public void CheckMandeatory_ShouldReturnFalse_WhenElementIsMandatoryButDeactivateMandatory()
    {
        // Arrange
        var element = new Element { Mandatory = true, AbleToDeactivateMandatory = true };
        var filledElement = new FilledElements { DeactivateMandatory = true };
        var addressField = new Address(element, filledElement, false);

        // Act
        var result = addressField.CheckMandeatory();

        // Assert
        Assert.False(result);
    }
}
