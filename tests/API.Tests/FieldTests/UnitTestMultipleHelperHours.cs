using System.Text.Json;
using HVO.Domain;
using HVO.Fields;
using Xunit;

namespace API.Tests.FieldTests;

public class UnitTestMultipleHelperHours
{
    private static Element MakeElement(bool mandatory = true) => new()
    {
        Name = "Helferstunden",
        ID = "el-1",
        Type = "MultipleHelperHours",
        Mandatory = mandatory
    };

    [Fact]
    public void ValidateTemplate_NameSet_ReturnsTrue()
    {
        var field = new MultipleHelperHours(MakeElement(), null, false);
        Assert.True(field.ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_NameMissing_ReturnsFalse()
    {
        var element = MakeElement();
        element.Name = "";
        var field = new MultipleHelperHours(element, null, false);
        Assert.False(field.ValidateTemplate());
    }

    [Fact]
    public void ValidateFilledElements_MandatoryFullEntry_ReturnsTrue()
    {
        var filled = new FilledElements
        {
            ID = "fe-1",
            Value = new List<string?>
            {
                JsonSerializer.Serialize(new { UserId = (string?)null, UserName = "Max Muster", Start = "2026-09-14T08:00:00", End = "2026-09-14T12:00:00" })
            }
        };

        var field = new MultipleHelperHours(MakeElement(), filled, false);
        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_WithValidSystemUserId_ReturnsTrue()
    {
        var filled = new FilledElements
        {
            ID = "fe-1",
            Value = new List<string?>
            {
                JsonSerializer.Serialize(new { UserId = Guid.NewGuid().ToString(), UserName = "Max Muster", Start = "2026-09-14T08:00:00", End = "2026-09-14T12:00:00" })
            }
        };

        var field = new MultipleHelperHours(MakeElement(), filled, false);
        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_InvalidUserId_ReturnsFalse()
    {
        var filled = new FilledElements
        {
            ID = "fe-1",
            Value = new List<string?>
            {
                JsonSerializer.Serialize(new { UserId = "not-a-guid", UserName = "Max Muster", Start = "2026-09-14T08:00:00", End = "2026-09-14T12:00:00" })
            }
        };

        var field = new MultipleHelperHours(MakeElement(), filled, false);
        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_MandatoryMissingStart_ReturnsFalse()
    {
        var filled = new FilledElements
        {
            ID = "fe-1",
            Value = new List<string?>
            {
                JsonSerializer.Serialize(new { UserId = (string?)null, UserName = "Max Muster", Start = "", End = "2026-09-14T12:00:00" })
            }
        };

        var field = new MultipleHelperHours(MakeElement(), filled, false);
        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_EndBeforeStart_ReturnsFalse()
    {
        var filled = new FilledElements
        {
            ID = "fe-1",
            Value = new List<string?>
            {
                JsonSerializer.Serialize(new { UserId = (string?)null, UserName = "Max Muster", Start = "2026-09-14T12:00:00", End = "2026-09-14T08:00:00" })
            }
        };

        var field = new MultipleHelperHours(MakeElement(), filled, false);
        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_NonMandatoryAllEmpty_ReturnsTrue()
    {
        var filled = new FilledElements
        {
            ID = "fe-1",
            Value = new List<string?> { JsonSerializer.Serialize(new { UserId = (string?)null, UserName = "", Start = "", End = "" }) }
        };

        var field = new MultipleHelperHours(MakeElement(mandatory: false), filled, false);
        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_MandatoryAllEmpty_ReturnsFalse()
    {
        var filled = new FilledElements
        {
            ID = "fe-1",
            Value = new List<string?> { JsonSerializer.Serialize(new { UserId = (string?)null, UserName = "", Start = "", End = "" }) }
        };

        var field = new MultipleHelperHours(MakeElement(mandatory: true), filled, false);
        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_MultipleEntries_AllFull_ReturnsTrue()
    {
        var filled = new FilledElements
        {
            ID = "fe-1",
            Value = new List<string?>
            {
                JsonSerializer.Serialize(new { UserId = Guid.NewGuid().ToString(), UserName = "Max Muster", Start = "2026-09-14T08:00:00", End = "2026-09-14T12:00:00" }),
                JsonSerializer.Serialize(new { UserId = (string?)null, UserName = "Guest Helper", Start = "2026-09-14T09:00:00", End = "2026-09-14T10:30:00" })
            }
        };

        var field = new MultipleHelperHours(MakeElement(), filled, false);
        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_MultipleEntries_OneIncomplete_ReturnsFalse()
    {
        var filled = new FilledElements
        {
            ID = "fe-1",
            Value = new List<string?>
            {
                JsonSerializer.Serialize(new { UserId = (string?)null, UserName = "Max Muster", Start = "2026-09-14T08:00:00", End = "2026-09-14T12:00:00" }),
                JsonSerializer.Serialize(new { UserId = (string?)null, UserName = "Guest Helper", Start = "", End = "2026-09-14T10:30:00" })
            }
        };

        var field = new MultipleHelperHours(MakeElement(), filled, false);
        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_OptionalField_PartialEntry_ReturnsFalse()
    {
        // Only empty rows are allowed, even if the field is optional.
        var filled = new FilledElements
        {
            ID = "fe-1",
            Value = new List<string?>
            {
                JsonSerializer.Serialize(new { UserId = (string?)null, UserName = "Max Muster", Start = "", End = "" })
            }
        };

        var field = new MultipleHelperHours(MakeElement(mandatory: false), filled, false);
        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_AbandonedEmptyRowAlongsideFullRow_ReturnsTrue()
    {
        var filled = new FilledElements
        {
            ID = "fe-1",
            Value = new List<string?>
            {
                JsonSerializer.Serialize(new { UserId = (string?)null, UserName = "Max Muster", Start = "2026-09-14T08:00:00", End = "2026-09-14T12:00:00" }),
                // Empty row
                JsonSerializer.Serialize(new { UserId = (string?)null, UserName = "", Start = "", End = "" })
            }
        };

        var field = new MultipleHelperHours(MakeElement(), filled, false);
        Assert.True(field.ValidateFilledElements());
    }
}
