using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestYesNo
{
    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenElementOptionsIsNull()
    {
        // Arrange
        var element = new Element { Name = "Test", Options = null };
        var yesNo = new YesNo(element, null, null);

        // Act
        var result = yesNo.ValidateTemplate();

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenElementNameIsNullOrWhiteSpace()
    {
        // Arrange
        var element = new Element
        {
            Name = " ",
            Options = new List<string>
            {
                "{\"Name\":\"Ja\",\"Type\":\"true\"}",
                "{\"Name\":\"Nein\",\"Type\":\"false\"}"
            }
        };
        var yesNo = new YesNo(element, null, null);

        // Act
        var result = yesNo.ValidateTemplate();

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenElementNameIsNotNullOrWhiteSpaceAndOptionsAreValid()
    {
        // Arrange
        var element = new Element
        {
            Name = "test",
            Options = new List<string>
            {
                "{\"Name\":\"Ja\",\"Type\":\"true\"}",
                "{\"Name\":\"Nein\",\"Type\":\"false\"}"
            }
        };
        var yesNo = new YesNo(element, null, null);

        // Act
        var result = yesNo.ValidateTemplate();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        // Arrange
        var element = new Element
        {
            Name = "test",
            Options = new List<string>
            {
                "{\"Name\":\"Ja\",\"Type\":\"true\"}",
                "{\"Name\":\"Nein\",\"Type\":\"false\"}"
            }
        };
        var yesNo = new YesNo(element, null, null);

        // Act
        var result = yesNo.ValidateFilledElements();

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementValueCountIsGreaterThanOne()
    {
        // Arrange
        var element = new Element
        {
            Name = "test",
            Options = new List<string>
            {
                "{\"Name\":\"Ja\",\"Type\":\"true\"}",
                "{\"Name\":\"Nein\",\"Type\":\"false\"}"
            }
        };
        var filledElement = new FilledElements { Value = new List<string> { "true", "false" } };
        var yesNo = new YesNo(element, filledElement, null);

        // Act
        var result = yesNo.ValidateFilledElements();

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementValueIsValidBoolean()
    {
        // Arrange
        var element = new Element
        {
            Name = "test",
            Options = new List<string>
            {
                "{\"Name\":\"Ja\",\"Type\":\"true\"}",
                "{\"Name\":\"Nein\",\"Type\":\"false\"}"
            }
        };
        var filledElement = new FilledElements { Value = new List<string> { "true" } };
        var yesNo = new YesNo(element, filledElement, null);

        // Act
        var result = yesNo.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }
}
