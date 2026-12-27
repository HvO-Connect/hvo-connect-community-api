using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestDateTime
{
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenElementNameOrIDIsNotNullOrWhiteSpace()
    {
        var element = new Element { Name = "TestName", ID = "TestID" };
        var field = new HVO.Fields.DateTimeField(element, null, null);

        Assert.True(field.ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenElementNameAndIDAreNullOrWhiteSpace()
    {
        var element = new Element { Name = "", ID = "" };
        var field = new HVO.Fields.DateTimeField(element, null, null);

        Assert.False(field.ValidateTemplate());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        var element = new Element { Name = "TestName", ID = "TestID" };
        var field = new HVO.Fields.DateTimeField(element, null, null);

        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenValueCountIsGreaterThanOne()
    {
        var element = new Element { Name = "TestName", ID = "TestID" };
        var filledElements = new FilledElements { Value = ["2024-01-01 08:00", "2024-01-02 09:00"] };
        var field = new HVO.Fields.DateTimeField(element, filledElements, null);

        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenValueIsEmptyAndMandatoryTrue()
    {
        var element = new Element { Name = "TestName", ID = "TestID", Mandatory = true };
        var filledElements = new FilledElements { Value = [""] };
        var field = new HVO.Fields.DateTimeField(element, filledElements, null);

        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenValueIsEmptyAndMandatoryFalse()
    {
        var element = new Element { Name = "TestName", ID = "TestID", Mandatory = false };
        var filledElements = new FilledElements { Value = [""] };
        var field = new HVO.Fields.DateTimeField(element, filledElements, null);

        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenValueIsEmptyAndDraftTrue()
    {
        var element = new Element { Name = "TestName", ID = "TestID", Mandatory = true };
        var filledElements = new FilledElements { Value = [""] };
        var field = new HVO.Fields.DateTimeField(element, filledElements, true);

        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenValueIsValidDateTime()
    {
        var element = new Element { Name = "TestName", ID = "TestID" };
        var filledElements = new FilledElements { Value = ["2024-06-15 14:30"] };
        var field = new HVO.Fields.DateTimeField(element, filledElements, null);

        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenValueIsValidDateWithMidnight()
    {
        var element = new Element { Name = "TestName", ID = "TestID" };
        var filledElements = new FilledElements { Value = ["2024-06-15 00:00"] };
        var field = new HVO.Fields.DateTimeField(element, filledElements, null);

        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenValueIsNotParseable()
    {
        var element = new Element { Name = "TestName", ID = "TestID" };
        var filledElements = new FilledElements { Value = ["not-a-datetime"] };
        var field = new HVO.Fields.DateTimeField(element, filledElements, null);

        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenMandatoryDeactivatedAndValueIsEmpty()
    {
        var element = new Element { Name = "TestName", ID = "TestID", Mandatory = true, AbleToDeactivateMandatory = true };
        var filledElements = new FilledElements { Value = [""], DeactivateMandatory = true };
        var field = new HVO.Fields.DateTimeField(element, filledElements, null);

        Assert.True(field.ValidateFilledElements());
    }
}
