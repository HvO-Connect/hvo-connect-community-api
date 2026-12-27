using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestOdometer
{
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenNameSet()
    {
        var element = new Element { Name = "Kilometerstand", ID = "odo-1", Type = "Odometer", Options = new List<string> { "default" } };
        var field = new Odometer(element, null, false);

        var result = field.ValidateTemplate();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenStartEndAreValid()
    {
        var element = new Element { Name = "Kilometerstand", ID = "odo-1", Type = "Odometer", Options = new List<string> { "default" } };
        var filled = new FilledElements
        {
            Value = new List<string?>
            {
                "{\"Type\":\"Vehicle\",\"Value\":\"default\"}",
                "{\"Type\":\"Start\",\"Value\":\"12345\"}",
                "{\"Type\":\"End\",\"Value\":\"12390\"}"
            }
        };

        var field = new Odometer(element, filled, false);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenVehicleIsPresentAndAllowed()
    {
        var element = new Element { Name = "Kilometerstand", ID = "odo-1", Type = "Odometer", Options = new List<string> { "1/83-7", "2/55-3" } };
        var filled = new FilledElements
        {
            Value = new List<string?>
            {
                "{\"Type\":\"Vehicle\",\"Value\":\"1/83-7\"}",
                "{\"Type\":\"Start\",\"Value\":\"12345\"}",
                "{\"Type\":\"End\",\"Value\":\"12390\"}"
            }
        };

        var field = new Odometer(element, filled, false);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenVehicleNotInOptions()
    {
        var element = new Element { Name = "Kilometerstand", ID = "odo-1", Type = "Odometer", Options = new List<string> { "1/83-7" } };
        var filled = new FilledElements
        {
            Value = new List<string?>
            {
                "{\"Type\":\"Vehicle\",\"Value\":\"unknown\"}",
                "{\"Type\":\"Start\",\"Value\":\"12345\"}",
                "{\"Type\":\"End\",\"Value\":\"12390\"}"
            }
        };

        var field = new Odometer(element, filled, false);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenEndLessThanStart()
    {
        var element = new Element { Name = "Kilometerstand", ID = "odo-1", Type = "Odometer", Options = new List<string> { "default" } };
        var filled = new FilledElements
        {
            Value = new List<string?>
            {
                "{\"Type\":\"Vehicle\",\"Value\":\"default\"}",
                "{\"Type\":\"Start\",\"Value\":\"12390\"}",
                "{\"Type\":\"End\",\"Value\":\"12345\"}"
            }
        };

        var field = new Odometer(element, filled, false);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenValueNonNumeric()
    {
        var element = new Element { Name = "Kilometerstand", ID = "odo-1", Type = "Odometer", Options = new List<string> { "default" } };
        var filled = new FilledElements
        {
            Value = new List<string?>
            {
                "{\"Type\":\"Vehicle\",\"Value\":\"default\"}",
                "{\"Type\":\"Start\",\"Value\":\"abc\"}",
                "{\"Type\":\"End\",\"Value\":\"12345\"}"
            }
        };

        var field = new Odometer(element, filled, false);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenEmptyAndNotMandatory()
    {
        var element = new Element { Name = "Kilometerstand", ID = "odo-1", Type = "Odometer", Mandatory = false, Options = new List<string> { "default" } };
        var filled = new FilledElements
        {
            Value = new List<string?> { "" }
        };

        var field = new Odometer(element, filled, false);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenMissingEndAndMandatory()
    {
        var element = new Element { Name = "Kilometerstand", ID = "odo-1", Type = "Odometer", Mandatory = true, Options = new List<string> { "default" } };
        var filled = new FilledElements
        {
            Value = new List<string?> { "{\"Type\":\"Vehicle\",\"Value\":\"default\"}", "{\"Type\":\"Start\",\"Value\":\"12345\"}" }
        };

        var field = new Odometer(element, filled, false);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }
}
