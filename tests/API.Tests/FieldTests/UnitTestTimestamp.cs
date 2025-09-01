using HVO.Domain;
using HVO.Fields;
namespace API.Tests.FieldTests;

public class UnitTestTimestamp
{
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenElementNameOrIDIsNotNullOrWhiteSpace()
    {
        var element = new Element { Name = "TestName", ID = "TestID" };
        var timestampField = new Timestamp(element, null, null);

        var result = timestampField.ValidateTemplate();

        Assert.True(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenElementNameAndIDAreNullOrWhiteSpace()
    {
        var element = new Element { Name = "", ID = "" };
        var timestampField = new Timestamp(element, null, null);

        var result = timestampField.ValidateTemplate();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        var element = new Element { Name = "TestName", ID = "TestID" };
        var timestampField = new Timestamp(element, null, null);

        var result = timestampField.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementValueCountIsGreaterThanOne()
    {
        var element = new Element { Name = "TestName", ID = "TestID" };
        var filledElements = new FilledElements { Value = new List<string> { "2024-01-01 12:00", "2024-01-01 13:00" } };
        var timestampField = new Timestamp(element, filledElements, null);

        var result = timestampField.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementValueIsNullOrWhiteSpaceAndMandatoryTrue()
    {
        var element = new Element { Name = "TestName", ID = "TestID", Mandatory = true };
        var filledElements = new FilledElements { Value = new List<string> { "" } };
        var timestampField = new Timestamp(element, filledElements, null);

        var result = timestampField.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementValueIsNullOrWhiteSpaceAndMandatoryFalse()
    {
        var element = new Element { Name = "TestName", ID = "TestID", Mandatory = false };
        var filledElements = new FilledElements { Value = new List<string> { "" } };
        var timestampField = new Timestamp(element, filledElements, null);

        var result = timestampField.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementValueIsValidTimestamp()
    {
        var element = new Element { Name = "TestName", ID = "TestID" };
        var filledElements = new FilledElements { Value = new List<string> { "2024-01-01 12:00" } };
        var timestampField = new Timestamp(element, filledElements, null);

        var result = timestampField.ValidateFilledElements();

        Assert.True(result);
    }
}
