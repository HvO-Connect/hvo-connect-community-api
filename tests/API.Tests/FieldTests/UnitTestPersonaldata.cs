using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestPersonaldata
{
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenOptionsAreValid()
    {
        // Arrange
        var element = new Element { Options = new List<string> { "{\"Name\":\"Vorname\",\"Type\":\"Firstname\"}", "{\"Name\":\"Nachname\",\"Type\":\"Lastname\"}", "{\"Name\":\"Geburtstag\",\"Type\":\"Birthday\"}", "{\"Name\":\"Geschlecht\",\"Type\":\"Gender\"}" } };
        var personaldataField = new Personaldata(element, null, false);

        // Act
        var result = personaldataField.ValidateTemplate();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenOptionsAreValidButNotAll()
    {
        // Arrange
        var element = new Element { Options = new List<string> { "{\"Name\":\"Vorname\",\"Type\":\"Firstname\"}", "{\"Name\":\"Nachname\",\"Type\":\"Lastname\"}", "{\"Name\":\"Geburtstag\",\"Type\":\"Birthday\"}" } };
        var personaldataField = new Personaldata(element, null, false);

        // Act
        var result = personaldataField.ValidateTemplate();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenOptionsAreInvalid()
    {
        // Arrange
        var element = new Element { Options = new List<string> { "InvalidOption" } };
        var personaldataField = new Personaldata(element, null, false);

        // Act
        var result = personaldataField.ValidateTemplate();

        // Assert
        Assert.False(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsValid()
    {
        // Arrange
        var element = new Element { Options = new List<string> { "{\"Name\":\"Vorname\",\"Type\":\"Firstname\"}", "{\"Name\":\"Nachname\",\"Type\":\"Lastname\"}", "{\"Name\":\"Geburtstag\",\"Type\":\"Birthday\"}", "{\"Name\":\"Geschlecht\",\"Type\":\"Gender\"}" } };
        var filledElement = new FilledElements { Value = new List<string> { "{\"Type\":\"Firstname\",\"Value\":\"Max\"}", "{\"Type\":\"Lastname\",\"Value\":\"Mustermann\"}", "{\"Type\":\"Birthday\",\"Value\":\"01.01.1990\"}", "{\"Type\":\"Gender\",\"Value\":\"Männlich\"}" } };
        var personaldataField = new Personaldata(element, filledElement, false);

        // Act
        var result = personaldataField.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsNull()
    {
        // Arrange
        var element = new Element { Options = new List<string> { "{\"Name\":\"Vorname\",\"Type\":\"Firstname\"}", "{\"Name\":\"Nachname\",\"Type\":\"Lastname\"}", "{\"Name\":\"Geburtstag\",\"Type\":\"Birthday\"}", "{\"Name\":\"Geschlecht\",\"Type\":\"Gender\"}" } };
        var filledElement = new FilledElements { Value = new List<string> { "{\"Type\":\"Firstname\",\"Value\":\"\"}", "{\"Type\":\"Lastname\",\"Value\":\"\"}", "{\"Type\":\"Birthday\",\"Value\":\"\"}", "{\"Type\":\"Gender\",\"Value\":\"\"}" } };
        var personaldataField = new Personaldata(element, filledElement, false);

        // Act
        var result = personaldataField.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNullAndMandatory()
    {
        // Arrange
        var element = new Element { Mandatory = true, Options = new List<string> { "{\"Name\":\"Vorname\",\"Type\":\"Firstname\"}", "{\"Name\":\"Nachname\",\"Type\":\"Lastname\"}", "{\"Name\":\"Geburtstag\",\"Type\":\"Birthday\"}", "{\"Name\":\"Geschlecht\",\"Type\":\"Gender\"}" } };
        var filledElement = new FilledElements { Value = new List<string> { "{\"Type\":\"Firstname\",\"Value\":\"\"}", "{\"Type\":\"Lastname\",\"Value\":\"\"}", "{\"Type\":\"Birthday\",\"Value\":\"\"}", "{\"Type\":\"Gender\",\"Value\":\"\"}" } };
        var personaldataField = new Personaldata(element, filledElement, false);

        // Act
        var result = personaldataField.ValidateFilledElements();

        // Assert
        Assert.False(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsNullAndMandatoryAndDraft()
    {
        // Arrange
        var element = new Element { Mandatory = true, Options = new List<string> { "{\"Name\":\"Vorname\",\"Type\":\"Firstname\"}", "{\"Name\":\"Nachname\",\"Type\":\"Lastname\"}", "{\"Name\":\"Geburtstag\",\"Type\":\"Birthday\"}", "{\"Name\":\"Geschlecht\",\"Type\":\"Gender\"}" } };
        var filledElement = new FilledElements { Value = new List<string> { "{\"Type\":\"Firstname\",\"Value\":\"\"}", "{\"Type\":\"Lastname\",\"Value\":\"\"}", "{\"Type\":\"Birthday\",\"Value\":\"\"}", "{\"Type\":\"Gender\",\"Value\":\"\"}" } };
        var personaldataField = new Personaldata(element, filledElement, true);

        // Act
        var result = personaldataField.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }
}
