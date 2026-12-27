using System.Text.Json;
using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestAlarmAutofill
{
    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenOptionsAreNull()
    {
        var element = new Element { Options = null };
        var alarm = new AlarmAutofill(element, null, null);

        var result = alarm.ValidateTemplate();

        Assert.False(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenOptionsAreValid()
    {
        var element = new Element { Name = "alarm1", Options = new List<string> { JsonSerializer.Serialize(new OptionClass { Type = "ID" }) } };
        var alarm = new AlarmAutofill(element, null, null);

        var result = alarm.ValidateTemplate();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        var element = new Element();
        var alarm = new AlarmAutofill(element, null, null);

        var result = alarm.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenValueIsNullOrWhiteSpace()
    {
        var element = new Element();
        var filledElement = new FilledElements { Value = new List<string> { " " } };
        var alarm = new AlarmAutofill(element, filledElement, null);

        var result = alarm.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenValuesAreValid()
    {
        var element = new Element { Options = new List<string> { JsonSerializer.Serialize(new OptionClass { Type = "ID" }) } };
        var filledElement = new FilledElements { Value = new List<string> { JsonSerializer.Serialize(new ValueClass { Type = "ID", Value = "247" }) } };
        var alarm = new AlarmAutofill(element, filledElement, null);

        var result = alarm.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenAlarmzeitIsNotIso()
    {
        var element = new Element { Options = new List<string> { JsonSerializer.Serialize(new OptionClass { Type = "Alarmzeit" }) } };
        var filledElement = new FilledElements { Value = new List<string> { JsonSerializer.Serialize(new ValueClass { Type = "Alarmzeit", Value = "not-a-date" }) } };
        var alarm = new AlarmAutofill(element, filledElement, null);

        var result = alarm.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenAlarmzeitIsIso()
    {
        var element = new Element { Options = new List<string> { JsonSerializer.Serialize(new OptionClass { Type = "Alarmzeit" }) } };
        var filledElement = new FilledElements { Value = new List<string> { JsonSerializer.Serialize(new ValueClass { Type = "Alarmzeit", Value = "2026-02-07T14:32:00+01:00" }) } };
        var alarm = new AlarmAutofill(element, filledElement, null);

        var result = alarm.ValidateFilledElements();

        Assert.True(result);
    }
}
