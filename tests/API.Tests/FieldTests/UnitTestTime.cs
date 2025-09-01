using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestTime
{
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenElementNameOrIDIsNotNullOrWhiteSpace()
    {
        var element = new Element { Name = "TestName", ID = "TestID" };
        var timeField = new Time(element, null, null);

        var result = timeField.ValidateTemplate();

        Assert.True(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenElementNameAndIDAreNullOrWhiteSpace()
    {
        var element = new Element { Name = "", ID = "" };
        var timeField = new Time(element, null, null);

        var result = timeField.ValidateTemplate();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        var element = new Element { Name = "TestName", ID = "TestID" };
        var timeField = new Time(element, null, null);

        var result = timeField.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementValueCountIsGreaterThanOne()
    {
        var element = new Element { Name = "TestName", ID = "TestID" };
        var filledElements = new FilledElements { Value = new List<string> { "12:00", "13:00" } };
        var timeField = new Time(element, filledElements, null);

        var result = timeField.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementValueIsNullOrWhiteSpaceAndMendetoryTrue()
    {
        var element = new Element { Name = "TestName", ID = "TestID", Mandatory = true };
        var filledElements = new FilledElements { Value = new List<string> { "" } };
        var timeField = new Time(element, filledElements, null);

        var result = timeField.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementValueIsNullOrWhiteSpaceAndMendetoryFalse()
    {
        var element = new Element { Name = "TestName", ID = "TestID", Mandatory = false };
        var filledElements = new FilledElements { Value = new List<string> { "" } };
        var timeField = new Time(element, filledElements, null);

        var result = timeField.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementValueIsValidTime()
    {
        var element = new Element { Name = "TestName", ID = "TestID" };
        var filledElements = new FilledElements { Value = new List<string> { "12:00" } };
        var timeField = new Time(element, filledElements, null);

        var result = timeField.ValidateFilledElements();

        Assert.True(result);
    }
}
