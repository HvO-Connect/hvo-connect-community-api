using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestDate
{
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenElementNameOrIDIsNotNullOrWhiteSpace()
    {
        var element = new Element { Name = "TestName", ID = "TestID" };
        var dateField = new Date(element, null, null);

        var result = dateField.ValidateTemplate();

        Assert.True(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenElementNameAndIDAreNullOrWhiteSpace()
    {
        var element = new Element { Name = "", ID = "" };
        var dateField = new Date(element, null, null);

        var result = dateField.ValidateTemplate();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        var element = new Element { Name = "TestName", ID = "TestID" };
        var dateField = new Date(element, null, null);

        var result = dateField.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementValueCountIsGreaterThanOne()
    {
        var element = new Element { Name = "TestName", ID = "TestID" };
        var filledElements = new FilledElements { Value = new List<string> { "2024-01-01", "2024-01-02" } };
        var dateField = new Date(element, filledElements, null);

        var result = dateField.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementValueIsNullOrWhiteSpaceAndMandatoryTrue()
    {
        var element = new Element { Name = "TestName", ID = "TestID", Mandatory = true };
        var filledElements = new FilledElements { Value = new List<string> { "" } };
        var dateField = new Date(element, filledElements, null);

        var result = dateField.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementValueIsNullOrWhiteSpaceAndMandatoryFalse()
    {
        var element = new Element { Name = "TestName", ID = "TestID", Mandatory = false };
        var filledElements = new FilledElements { Value = new List<string> { "" } };
        var dateField = new Date(element, filledElements, null);

        var result = dateField.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementValueIsValidDate()
    {
        var element = new Element { Name = "TestName", ID = "TestID" };
        var filledElements = new FilledElements { Value = new List<string> { "2024-01-01" } };
        var dateField = new Date(element, filledElements, null);

        var result = dateField.ValidateFilledElements();

        Assert.True(result);
    }
}
