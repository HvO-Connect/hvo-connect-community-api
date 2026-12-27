using System.Text.Json;
using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestMandatorySemantics
{
    [Fact]
    public void Measurement_Mandatory_OneFilled_ReturnsTrue()
    {
        var element = new Element
        {
            Options = new List<string>
            {
                JsonSerializer.Serialize(new OptionClass { Type = "Heartrate" }),
                JsonSerializer.Serialize(new OptionClass { Type = "Puls" })
            },
            Mandatory = true
        };

        var filled = new FilledElements
        {
            Value = new List<string>
            {
                JsonSerializer.Serialize(new ValueClass { Type = "Heartrate", Value = "80" }),
                JsonSerializer.Serialize(new ValueClass { Type = "Puls", Value = "" })
            }
        };

        var field = new Measurement(element, filled, false);
        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void Measurement_Mandatory_NoneFilled_ReturnsFalse()
    {
        var element = new Element
        {
            Options = new List<string>
            {
                JsonSerializer.Serialize(new OptionClass { Type = "Heartrate" }),
                JsonSerializer.Serialize(new OptionClass { Type = "Puls" })
            },
            Mandatory = true
        };

        var filled = new FilledElements
        {
            Value = new List<string>
            {
                JsonSerializer.Serialize(new ValueClass { Type = "Heartrate", Value = "" }),
                JsonSerializer.Serialize(new ValueClass { Type = "Puls", Value = "" })
            }
        };

        var field = new Measurement(element, filled, false);
        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void AlarmAutofill_Mandatory_OneFilled_ReturnsTrue()
    {
        var element = new Element
        {
            Options = new List<string>
            {
                JsonSerializer.Serialize(new OptionClass { Type = "ID" }),
                JsonSerializer.Serialize(new OptionClass { Type = "Meldetext" })
            },
            Mandatory = true
        };

        var filled = new FilledElements
        {
            Value = new List<string>
            {
                JsonSerializer.Serialize(new ValueClass { Type = "ID", Value = "247" }),
                JsonSerializer.Serialize(new ValueClass { Type = "Meldetext", Value = "" })
            }
        };

        var field = new AlarmAutofill(element, filled, false);
        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void AlarmAutofill_Mandatory_NoneFilled_ReturnsFalse()
    {
        var element = new Element
        {
            Options = new List<string>
            {
                JsonSerializer.Serialize(new OptionClass { Type = "ID" }),
                JsonSerializer.Serialize(new OptionClass { Type = "Meldetext" })
            },
            Mandatory = true
        };

        var filled = new FilledElements
        {
            Value = new List<string>
            {
                JsonSerializer.Serialize(new ValueClass { Type = "ID", Value = "" }),
                JsonSerializer.Serialize(new ValueClass { Type = "Meldetext", Value = "" })
            }
        };

        var field = new AlarmAutofill(element, filled, false);
        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void Address_Mandatory_OneFilled_ReturnsFalse()
    {
        var element = new Element
        {
            Options = new List<string>
            {
                JsonSerializer.Serialize(new OptionClass { Name = "Straße", Type = "Street" }),
                JsonSerializer.Serialize(new OptionClass { Name = "Stadt", Type = "City" })
            },
            Mandatory = true
        };

        var filled = new FilledElements
        {
            Value = new List<string>
            {
                JsonSerializer.Serialize(new ValueClass { Type = "Street", Value = "Musterstraße" }),
                JsonSerializer.Serialize(new ValueClass { Type = "City", Value = "" })
            }
        };

        var field = new Address(element, filled, false);
        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void Address_Mandatory_NoneFilled_ReturnsFalse()
    {
        var element = new Element
        {
            Options = new List<string>
            {
                JsonSerializer.Serialize(new OptionClass { Name = "Straße", Type = "Street" }),
                JsonSerializer.Serialize(new OptionClass { Name = "Stadt", Type = "City" })
            },
            Mandatory = true
        };

        var filled = new FilledElements
        {
            Value = new List<string>
            {
                JsonSerializer.Serialize(new ValueClass { Type = "Street", Value = "" }),
                JsonSerializer.Serialize(new ValueClass { Type = "City", Value = "" })
            }
        };

        var field = new Address(element, filled, false);
        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void Personaldata_Mandatory_OnlyFirstnameFilled_ReturnsFalse()
    {
        var element = new Element
        {
            Options = new List<string>
            {
                JsonSerializer.Serialize(new OptionClass { Name = "Vorname", Type = "Firstname" }),
                JsonSerializer.Serialize(new OptionClass { Name = "Nachname", Type = "Lastname" })
            },
            Mandatory = true
        };

        var filled = new FilledElements
        {
            Value = new List<string>
            {
                JsonSerializer.Serialize(new ValueClass { Type = "Firstname", Value = "Max" }),
                JsonSerializer.Serialize(new ValueClass { Type = "Lastname", Value = "" })
            }
        };

        var field = new Personaldata(element, filled, false);
        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void Personaldata_Mandatory_FirstAndLastnameFilled_ReturnsTrue()
    {
        var element = new Element
        {
            Options = new List<string>
            {
                JsonSerializer.Serialize(new OptionClass { Name = "Vorname", Type = "Firstname" }),
                JsonSerializer.Serialize(new OptionClass { Name = "Nachname", Type = "Lastname" })
            },
            Mandatory = true
        };

        var filled = new FilledElements
        {
            Value = new List<string>
            {
                JsonSerializer.Serialize(new ValueClass { Type = "Firstname", Value = "Max" }),
                JsonSerializer.Serialize(new ValueClass { Type = "Lastname", Value = "Mustermann" })
            }
        };

        var field = new Personaldata(element, filled, false);
        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void Personaldata_Mandatory_NoneFilled_ReturnsFalse()
    {
        var element = new Element
        {
            Options = new List<string>
            {
                JsonSerializer.Serialize(new OptionClass { Name = "Vorname", Type = "Firstname" }),
                JsonSerializer.Serialize(new OptionClass { Name = "Nachname", Type = "Lastname" })
            },
            Mandatory = true
        };

        var filled = new FilledElements
        {
            Value = new List<string>
            {
                JsonSerializer.Serialize(new ValueClass { Type = "Firstname", Value = "" }),
                JsonSerializer.Serialize(new ValueClass { Type = "Lastname", Value = "" })
            }
        };

        var field = new Personaldata(element, filled, false);
        Assert.False(field.ValidateFilledElements());
    }
}
