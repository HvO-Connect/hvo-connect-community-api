using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestAddress
{
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenOptionsAreValid()
    {
        // Arrange
        var element = new Element { Options = new List<string> { "{\"Name\":\"Straße\",\"Type\":\"Street\"}", "{\"Name\":\"Stadt\",\"Type\":\"City\"}", "{\"Name\":\"Postleitzahl\",\"Type\":\"ZipCode\"}", "{\"Name\":\"Land\",\"Type\":\"Country\"}", "{\"Name\":\"Hausnummer\",\"Type\":\"house number\"}", "{\"Name\":\"Zusatz\",\"Type\":\"Addition\"}" } };
        var addressField = new Address(element, null, false);

        // Act
        var result = addressField.ValidateTemplate();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenOptionsAreValidButNotAll()
    {
        // Arrange
        var element = new Element { Options = new List<string> { "{\"Name\":\"Straße\",\"Type\":\"Street\"}", "{\"Name\":\"Stadt\",\"Type\":\"City\"}", "{\"Name\":\"Postleitzahl\",\"Type\":\"ZipCode\"}", "{\"Name\":\"Hausnummer\",\"Type\":\"house number\"}" } };
        var addressField = new Address(element, null, false);

        // Act
        var result = addressField.ValidateTemplate();

        // Assert
        Assert.True(result);
    }
    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenOptionsAreNull()
    {
        // Arrange
        var element = new Element { Options = null };
        var addressField = new Address(element, null, false);

        // Act
        var result = addressField.ValidateTemplate();

        // Assert
        Assert.False(result);
    }
    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenOptionsAreInvalid()
    {
        // Arrange
        var element = new Element { Options = new List<string> { "InvalidOption" } };
        var addressField = new Address(element, null, false);

        // Act
        var result = addressField.ValidateTemplate();

        // Assert
        Assert.False(result);

        // To Many Options
        var toManyOptionselement = new Element { Options = new List<string> { "{\"Name\":\"Straße\",\"Type\":\"Street\"}", "{\"Name\":\"Stadt\",\"Type\":\"City\"}", "{\"Name\":\"Postleitzahl\",\"Type\":\"ZipCode\"}", "{\"Name\":\"Land\",\"Type\":\"Country\"}", "{\"Name\":\"Hausnummer\",\"Type\":\"house number\"}", "{\"Name\":\"Hausnummer\",\"Type\":\"house number\"}", "{\"Name\":\"Hausnummer\",\"Type\":\"house number\"}", "{\"Name\":\"Zusatz\",\"Type\":\"Addition\"}" } };
        var toManyAddressField = new Address(toManyOptionselement, null, false);
        var toManyResult = toManyAddressField.ValidateTemplate();
        Assert.False(toManyResult);

        // False Options
        var falseOptionselement = new Element { Options = new List<string> { "{\"Name\":\"Straße\",\"Type\":\"Street\"}", "{\"Name\":\"Stadt\",\"Type\":\"Affe\"}", "{\"Name\":\"Postleitzahl\",\"Type\":\"ZipCode\"}", "{\"Name\":\"Land\",\"Type\":\"Country\"}", "{\"Name\":\"Hausnummer\",\"Type\":\"house number\"}", "{\"Name\":\"Zusatz\",\"Type\":\"Addition\"}", "{\"Name\":\"Zusatz\",\"Type\":\"Addition\"}" } };
        var falseOptionsAddressField = new Address(falseOptionselement, null, false);
        var falseOptionsResult = falseOptionsAddressField.ValidateTemplate();
        Assert.False(falseOptionsResult);
    }
    [Fact]
    public void ShouldReturnTrue_WhenFilledElementIsValid()
    {
        // Arrange
        var element = new Element { Options = new List<string> { "{\"Name\":\"Straße\",\"Type\":\"Street\"}", "{\"Name\":\"Stadt\",\"Type\":\"City\"}", "{\"Name\":\"Postleitzahl\",\"Type\":\"ZipCode\"}", "{\"Name\":\"Land\",\"Type\":\"Country\"}", "{\"Name\":\"Hausnummer\",\"Type\":\"house number\"}", "{\"Name\":\"Zusatz\",\"Type\":\"Addition\"}" } };
        var filledElement = new FilledElements { Value = new List<string> { "{\"Type\":\"Street\",\"Value\":\"Musterstraße\"}", "{\"Type\":\"City\",\"Value\":\"Musterstadt\"}", "{\"Type\":\"ZipCode\",\"Value\":\"12345\"}", "{\"Type\":\"Country\",\"Value\":\"Deutschland\"}", "{\"Type\":\"house number\",\"Value\":\"1\"}", "{\"Type\":\"Addition\",\"Value\":\"a\"}" } };
        var addressField = new Address(element, filledElement, false);

        // Act
        var result = addressField.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ShouldReturnFalse_WhenFilledElementIsInvalid()
    {
        var element = new Element { Options = new List<string> { "{\"Name\":\"Straße\",\"Type\":\"Street\"}", "{\"Name\":\"Stadt\",\"Type\":\"City\"}" }, Mandatory = true };
        var filledElement = new FilledElements { Value = new List<string> { "{\"Type\":\"Street\",\"Value\":\"Musterstraße\"}", "{\"Type\":\"City\",\"Value\":\"Musterstadt\"}", "{\"Type\":\"ZipCode\",\"Value\":\"12345\"}", "{\"Type\":\"Country\",\"Value\":\"Deutschland\"}", "{\"Type\":\"house number\",\"Value\":\"1\"}", "{\"Type\":\"Addition\",\"Value\":\"a\"}" } };
        var addressField = new Address(element, filledElement, false);
        var result = addressField.ValidateFilledElements();
        Assert.False(result);

        var addressFieldNull = new Address(element, null, false);
        var addressNullResult = addressFieldNull.ValidateFilledElements();
        Assert.False(addressNullResult);

        var filledElementNull = new FilledElements { Value = null! };
        var addressFieldFilledElementNull = new Address(element, filledElementNull, false);
        var addressFilledElementNullResult = addressFieldFilledElementNull.ValidateFilledElements();
        Assert.False(addressFilledElementNullResult);

        var filledElementEmpty = new FilledElements { Value = new List<string> { } };
        var addressFieldFilledElementEmpty = new Address(element, filledElementEmpty, false);
        var addressFilledElementEmptyResult = addressFieldFilledElementEmpty.ValidateFilledElements();
        Assert.False(addressFilledElementEmptyResult);

        var filledElementEmptyString = new FilledElements { Value = new List<string> { "" } };
        var addressFieldFilledElementEmptyString = new Address(element, filledElementEmptyString, false);
        var addressFilledElementEmptyStringResult = addressFieldFilledElementEmptyString.ValidateFilledElements();
        Assert.False(addressFilledElementEmptyStringResult);

        var filledElementEmptyValue = new FilledElements { Value = new List<string> { "{\"Type\":\"Street\",\"Value\":\"\"}", "{\"Type\":\"City\",\"Value\":\"\"}" } };
        var addressFieldFilledElementEmptyValue = new Address(element, filledElementEmptyValue, false);
        var addressFilledElementEmptyValueResult = addressFieldFilledElementEmptyValue.ValidateFilledElements();
        Assert.False(addressFilledElementEmptyValueResult);
    }
}
