using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestYesNo
{
    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenElementOptionsIsNull()
    {
        var element = new Element { Name = "Test", Options = null };
        var yesNo = new YesNo(element, null, null);

        var result = yesNo.ValidateTemplate();

        Assert.False(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenElementNameIsNullOrWhiteSpace()
    {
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

        var result = yesNo.ValidateTemplate();

        Assert.False(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenElementNameIsNotNullOrWhiteSpaceAndOptionsAreValid()
    {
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

        var result = yesNo.ValidateTemplate();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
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

        var result = yesNo.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementValueCountIsGreaterThanOne()
    {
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

        var result = yesNo.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementValueIsValidBoolean()
    {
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

        var result = yesNo.ValidateFilledElements();

        Assert.True(result);
    }
}
