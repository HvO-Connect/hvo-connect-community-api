using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestAddress
{
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenOptionsAreValid()
    {
        var element = new Element { Options = new List<string> { "{\"Name\":\"Straße\",\"Type\":\"Street\"}", "{\"Name\":\"Stadt\",\"Type\":\"City\"}", "{\"Name\":\"Postleitzahl\",\"Type\":\"ZipCode\"}", "{\"Name\":\"Land\",\"Type\":\"Country\"}", "{\"Name\":\"Hausnummer\",\"Type\":\"house number\"}", "{\"Name\":\"Zusatz\",\"Type\":\"Addition\"}" } };
        var addressField = new Address(element, null, false);

        var result = addressField.ValidateTemplate();

        Assert.True(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenOptionsAreValidButNotAll()
    {
        var element = new Element { Options = new List<string> { "{\"Name\":\"Straße\",\"Type\":\"Street\"}", "{\"Name\":\"Stadt\",\"Type\":\"City\"}", "{\"Name\":\"Postleitzahl\",\"Type\":\"ZipCode\"}", "{\"Name\":\"Hausnummer\",\"Type\":\"house number\"}" } };
        var addressField = new Address(element, null, false);

        var result = addressField.ValidateTemplate();

        Assert.True(result);
    }
    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenOptionsAreNull()
    {
        var element = new Element { Options = null };
        var addressField = new Address(element, null, false);

        var result = addressField.ValidateTemplate();

        Assert.False(result);
    }
    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenOptionsAreInvalid()
    {
        var element = new Element { Options = new List<string> { "InvalidOption" } };
        var addressField = new Address(element, null, false);

        var result = addressField.ValidateTemplate();

        Assert.False(result);

        var toManyOptionselement = new Element { Options = new List<string> { "{\"Name\":\"Straße\",\"Type\":\"Street\"}", "{\"Name\":\"Stadt\",\"Type\":\"City\"}", "{\"Name\":\"Postleitzahl\",\"Type\":\"ZipCode\"}", "{\"Name\":\"Land\",\"Type\":\"Country\"}", "{\"Name\":\"Hausnummer\",\"Type\":\"house number\"}", "{\"Name\":\"Hausnummer\",\"Type\":\"house number\"}", "{\"Name\":\"Hausnummer\",\"Type\":\"house number\"}", "{\"Name\":\"Zusatz\",\"Type\":\"Addition\"}" } };
        var toManyAddressField = new Address(toManyOptionselement, null, false);
        var toManyResult = toManyAddressField.ValidateTemplate();
        Assert.False(toManyResult);

        var falseOptionselement = new Element { Options = new List<string> { "{\"Name\":\"Straße\",\"Type\":\"Street\"}", "{\"Name\":\"Stadt\",\"Type\":\"Affe\"}", "{\"Name\":\"Postleitzahl\",\"Type\":\"ZipCode\"}", "{\"Name\":\"Land\",\"Type\":\"Country\"}", "{\"Name\":\"Hausnummer\",\"Type\":\"house number\"}", "{\"Name\":\"Zusatz\",\"Type\":\"Addition\"}", "{\"Name\":\"Zusatz\",\"Type\":\"Addition\"}" } };
        var falseOptionsAddressField = new Address(falseOptionselement, null, false);
        var falseOptionsResult = falseOptionsAddressField.ValidateTemplate();
        Assert.False(falseOptionsResult);
    }
    [Fact]
    public void ShouldReturnTrue_WhenFilledElementIsValid()
    {
        var element = new Element { Options = new List<string> { "{\"Name\":\"Straße\",\"Type\":\"Street\"}", "{\"Name\":\"Stadt\",\"Type\":\"City\"}", "{\"Name\":\"Postleitzahl\",\"Type\":\"ZipCode\"}", "{\"Name\":\"Land\",\"Type\":\"Country\"}", "{\"Name\":\"Hausnummer\",\"Type\":\"house number\"}", "{\"Name\":\"Zusatz\",\"Type\":\"Addition\"}" } };
        var filledElement = new FilledElements { Value = new List<string> { "{\"Type\":\"Street\",\"Value\":\"Musterstraße\"}", "{\"Type\":\"City\",\"Value\":\"Musterstadt\"}", "{\"Type\":\"ZipCode\",\"Value\":\"12345\"}", "{\"Type\":\"Country\",\"Value\":\"Deutschland\"}", "{\"Type\":\"house number\",\"Value\":\"1\"}", "{\"Type\":\"Addition\",\"Value\":\"a\"}" } };
        var addressField = new Address(element, filledElement, false);

        var result = addressField.ValidateFilledElements();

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

    private static Element MandatoryStreetCityTemplate() => new()
    {
        Name = "Zielort",
        Mandatory = true,
        Options = ["{\"Name\":\"Straße\",\"Type\":\"Street\"}", "{\"Name\":\"Stadt\",\"Type\":\"City\"}", "{\"Name\":\"Land\",\"Type\":\"Country\"}"]
    };

    private static bool IsValidAddress(params string[] values) =>
        new Address(MandatoryStreetCityTemplate(), new FilledElements { Value = values.Cast<string?>().ToList() }, false).ValidateFilledElements();

    [Fact]
    public void Name_IsAcceptedWithoutTemplateOption()
    {
        Assert.True(IsValidAddress(
            "{\"Type\":\"Name\",\"Value\":\"Klinikum Musterstadt\"}",
            "{\"Type\":\"Street\",\"Value\":\"Musterstraße\"}", "{\"Type\":\"City\",\"Value\":\"Musterstadt\"}", "{\"Type\":\"Country\",\"Value\":\"\"}"));
    }

    [Fact]
    public void Name_IsOptional_EvenInAMandatoryField()
    {
        // Addresses entered by hand have no name.
        Assert.True(IsValidAddress(
            "{\"Type\":\"Street\",\"Value\":\"Musterstraße\"}", "{\"Type\":\"City\",\"Value\":\"Musterstadt\"}", "{\"Type\":\"Country\",\"Value\":\"\"}"));
        Assert.True(IsValidAddress(
            "{\"Type\":\"Name\",\"Value\":\"\"}",
            "{\"Type\":\"Street\",\"Value\":\"Musterstraße\"}", "{\"Type\":\"City\",\"Value\":\"Musterstadt\"}", "{\"Type\":\"Country\",\"Value\":\"\"}"));
    }

    [Fact]
    public void Name_DoesNotReplaceRequiredValues()
    {
        Assert.False(IsValidAddress(
            "{\"Type\":\"Name\",\"Value\":\"Klinikum Musterstadt\"}",
            "{\"Type\":\"Street\",\"Value\":\"\"}", "{\"Type\":\"City\",\"Value\":\"Musterstadt\"}", "{\"Type\":\"Country\",\"Value\":\"\"}"));
    }

    [Fact]
    public void Name_MaySendOnlyOnce()
    {
        Assert.False(IsValidAddress(
            "{\"Type\":\"Name\",\"Value\":\"A\"}", "{\"Type\":\"Name\",\"Value\":\"B\"}",
            "{\"Type\":\"Street\",\"Value\":\"Musterstraße\"}", "{\"Type\":\"City\",\"Value\":\"Musterstadt\"}", "{\"Type\":\"Country\",\"Value\":\"\"}"));
    }

    [Fact]
    public void Name_IsNotATemplateOption()
    {
        var element = new Element { Options = ["{\"Name\":\"Name\",\"Type\":\"Name\"}", "{\"Name\":\"Straße\",\"Type\":\"Street\"}"] };
        Assert.False(new Address(element, null, false).ValidateTemplate());
    }

    [Fact]
    public void Compose_RendersNameAboveTheAddress()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var field = new Address(MandatoryStreetCityTemplate(), new FilledElements
        {
            Value = ["{\"Type\":\"Name\",\"Value\":\"Klinikum Musterstadt\"}", "{\"Type\":\"Street\",\"Value\":\"Musterstraße\"}",
                "{\"Type\":\"City\",\"Value\":\"Musterstadt\"}", "{\"Type\":\"Country\",\"Value\":\"\"}"]
        }, false);

        var pdf = Document.Create(doc => doc.Page(page => page.Content().Element(c => field.Compose(c, Colors.Black))))
            .GeneratePdf();

        Assert.NotEmpty(pdf);
    }
}
