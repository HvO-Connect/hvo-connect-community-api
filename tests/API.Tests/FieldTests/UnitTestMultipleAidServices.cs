using System.Text.Json;
using HVO.Domain;
using HVO.Fields;
using Xunit;

namespace API.Tests.FieldTests;

public class UnitTestMultipleAidServices
{
    private static string OptionJson(string name, string type) => JsonSerializer.Serialize(new { Name = name, Type = type });

    [Fact]
    public void ValidateFilledElements_MandatoryFullEntry_ReturnsTrue()
    {
        var element = new Element
        {
            Name = "Aid Services",
            ID = "el-1",
            Type = "MultipleAidServices",
            Mandatory = true,
            Options = new List<string>
            {
                OptionJson("Patient", "PatientName"),
                OptionJson("Time", "Time"),
                OptionJson("Description", "AidDescription")
            }
        };

        var filled = new FilledElements
        {
            ID = "fe-1",
            Value = new List<string?>
            {
                JsonSerializer.Serialize(new { PatientName = "Müller", Time = "12:00", AidDescription = "Test" })
            }
        };

        var field = new MultipleAidServices(element, filled, false);
        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_MandatoryIncomplete_ReturnsFalse()
    {
        var element = new Element
        {
            Name = "Aid Services",
            ID = "el-1",
            Type = "MultipleAidServices",
            Mandatory = true,
            Options = new List<string>
            {
                OptionJson("Patient", "PatientName"),
                OptionJson("Time", "Time"),
                OptionJson("Description", "AidDescription")
            }
        };

        var filled = new FilledElements
        {
            ID = "fe-1",
            Value = new List<string?>
            {
                JsonSerializer.Serialize(new { PatientName = "Müller", Time = "", AidDescription = "" })
            }
        };

        var field = new MultipleAidServices(element, filled, false);
        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_NonMandatoryAllEmpty_ReturnsTrue()
    {
        var element = new Element
        {
            Name = "Aid Services",
            ID = "el-1",
            Type = "MultipleAidServices",
            Mandatory = false,
            Options = new List<string>
            {
                OptionJson("Patient", "PatientName"),
                OptionJson("Time", "Time"),
                OptionJson("Description", "AidDescription")
            }
        };

        var filled = new FilledElements
        {
            ID = "fe-1",
            Value = new List<string?> { JsonSerializer.Serialize(new { PatientName = "", Time = "", AidDescription = "" }) }
        };

        var field = new MultipleAidServices(element, filled, false);
        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_MultipleEntries_AllFull_ReturnsTrue()
    {
        var element = new Element
        {
            Name = "Aid Services",
            ID = "el-1",
            Type = "MultipleAidServices",
            Mandatory = true,
            Options = new List<string>
            {
                OptionJson("Patient", "PatientName"),
                OptionJson("Time", "Time"),
                OptionJson("Description", "AidDescription")
            }
        };

        var filled = new FilledElements
        {
            ID = "fe-1",
            Value = new List<string?>
            {
                JsonSerializer.Serialize(new { PatientName = "Müller", Time = "12:00", AidDescription = "Test1" }),
                JsonSerializer.Serialize(new { PatientName = "Meier", Time = "12:05", AidDescription = "Test2" })
            }
        };

        var field = new MultipleAidServices(element, filled, false);
        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_MultipleEntries_OnlyHalfFilled_ReturnsFalse()
    {
        var element = new Element
        {
            Name = "Aid Services",
            ID = "el-1",
            Type = "MultipleAidServices",
            Mandatory = true,
            Options = new List<string>
            {
                OptionJson("Patient", "PatientName"),
                OptionJson("Time", "Time"),
                OptionJson("Description", "AidDescription")
            }
        };

        var filled = new FilledElements
        {
            ID = "fe-1",
            Value = new List<string?>
            {
                // Not complete
                JsonSerializer.Serialize(new { PatientName = "Müller", Time = "", AidDescription = "" }),
                // Not complete
                JsonSerializer.Serialize(new { PatientName = "", Time = "12:10", AidDescription = "" })
            }
        };

        var field = new MultipleAidServices(element, filled, false);
        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_MultipleEntries_OnlyHalfFilled_ReturnsTrue()
    {
        var element = new Element
        {
            Name = "Aid Services",
            ID = "el-1",
            Type = "MultipleAidServices",
            Mandatory = false,
            Options = new List<string>
            {
                OptionJson("Patient", "PatientName"),
                OptionJson("Time", "Time"),
                OptionJson("Description", "AidDescription")
            }
        };

        var filled = new FilledElements
        {
            ID = "fe-1",
            Value = new List<string?>
            {
                // Not complete
                JsonSerializer.Serialize(new { PatientName = "Müller", Time = "", AidDescription = "" }),
                // Not complete
                JsonSerializer.Serialize(new { PatientName = "", Time = "12:10", AidDescription = "" })
            }
        };

        var field = new MultipleAidServices(element, filled, false);
        Assert.True(field.ValidateFilledElements());
    }
}
