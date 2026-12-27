using System.Text.Json;
using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestStatusTimes
{
    private static List<string> FullFixedValues(string? uebernehmen = "2026-02-07T10:00:00+01:00",
        string? einsatzort = "2026-02-07T10:15:00+01:00",
        string? transport = "2026-02-07T10:30:00+01:00",
        string? zielort = "2026-02-07T11:00:00+01:00",
        string? einsatzende = "2026-02-07T11:30:00+01:00")
    {
        return new List<string>
        {
            JsonSerializer.Serialize(new ValueClass { Type = "Status3", Value = uebernehmen! }),
            JsonSerializer.Serialize(new ValueClass { Type = "Status4", Value = einsatzort! }),
            JsonSerializer.Serialize(new ValueClass { Type = "Status7", Value = transport! }),
            JsonSerializer.Serialize(new ValueClass { Type = "Status8", Value = zielort! }),
            JsonSerializer.Serialize(new ValueClass { Type = "Einsatzende", Value = einsatzende! }),
        };
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenNameIsMissing()
    {
        var element = new Element { Options = null };
        var field = new StatusTimes(element, null, null);

        var result = field.ValidateTemplate();

        Assert.False(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenOptionsAreNull()
    {
        var element = new Element { Name = "status", Options = null };
        var field = new StatusTimes(element, null, null);

        var result = field.ValidateTemplate();

        Assert.True(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenExtraOptionsAreValid()
    {
        var element = new Element
        {
            Name = "status",
            Options = new List<string>
            {
                JsonSerializer.Serialize(new OptionClass { Name = "Alarmzeit", Type = "Alarmzeit" }),
                JsonSerializer.Serialize(new OptionClass { Name = "Datum", Type = "Datum" }),
            }
        };
        var field = new StatusTimes(element, null, null);

        var result = field.ValidateTemplate();

        Assert.True(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenExtraOptionTypeIsNotAllowed()
    {
        var element = new Element
        {
            Name = "status",
            Options = new List<string> { JsonSerializer.Serialize(new OptionClass { Name = "Foo", Type = "Foo" }) }
        };
        var field = new StatusTimes(element, null, null);

        var result = field.ValidateTemplate();

        Assert.False(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenExtraOptionIsDuplicated()
    {
        var element = new Element
        {
            Name = "status",
            Options = new List<string>
            {
                JsonSerializer.Serialize(new OptionClass { Name = "Alarmzeit", Type = "Alarmzeit" }),
                JsonSerializer.Serialize(new OptionClass { Name = "Alarmzeit2", Type = "Alarmzeit" }),
            }
        };
        var field = new StatusTimes(element, null, null);

        var result = field.ValidateTemplate();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        var element = new Element { Name = "status" };
        var field = new StatusTimes(element, null, null);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenNothingFilledAndNotMandatory()
    {
        var element = new Element { Name = "status", Mandatory = false };
        var filledElement = new FilledElements { Value = new List<string?> { " " } };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenNothingFilledButMandatory()
    {
        var element = new Element { Name = "status", Mandatory = true };
        var filledElement = new FilledElements { Value = new List<string?>() };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenAllFixedStatusesAreValidIsoAndNotMandatory()
    {
        var element = new Element { Name = "status", Mandatory = false, Options = null };
        var filledElement = new FilledElements { Value = FullFixedValues()! };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenAnOptionalExtraIsMissingFromTheArrayEntirely()
    {
        // An empty alarm time may be missing completely if the field is optional.
        var element = new Element
        {
            Name = "status",
            Mandatory = false,
            Options = new List<string> { JsonSerializer.Serialize(new OptionClass { Name = "Alarmzeit", Type = "Alarmzeit" }) }
        };
        var filledElement = new FilledElements { Value = FullFixedValues()! };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenAFixedStatusIsMissingFromTheArrayAndFieldIsMandatory()
    {
        // A required status must not be missing.
        var element = new Element { Name = "status", Mandatory = true, Options = null };
        var values = FullFixedValues();
        values.RemoveAt(0);
        var filledElement = new FilledElements { Value = values! };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenStatus7IsMissingAndMandatoryIsDeactivated()
    {
        // If the field was deactivated, the five status times are optional.
        var element = new Element { Name = "status", Mandatory = true, AbleToDeactivateMandatory = true, Options = null };
        var values = FullFixedValues();
        values.RemoveAt(2);
        var filledElement = new FilledElements { Value = values!, DeactivateMandatory = true };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenStatus3IsMissingAndMandatoryIsDeactivated()
    {
        // A mission can be cancelled before status 3.
        var element = new Element { Name = "status", Mandatory = true, AbleToDeactivateMandatory = true, Options = null };
        var values = FullFixedValues();
        values.RemoveAt(0);
        var filledElement = new FilledElements { Value = values!, DeactivateMandatory = true };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenStatus4IsMissingAndMandatoryIsDeactivated()
    {
        var element = new Element { Name = "status", Mandatory = true, AbleToDeactivateMandatory = true, Options = null };
        var values = FullFixedValues();
        values.RemoveAt(1);
        var filledElement = new FilledElements { Value = values!, DeactivateMandatory = true };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenAlarmzeitIsMissingEvenIfMandatoryIsDeactivated()
    {
        // The alarm time stays required, even if the field was deactivated.
        var element = new Element
        {
            Name = "status",
            Mandatory = true,
            AbleToDeactivateMandatory = true,
            Options = new List<string> { JsonSerializer.Serialize(new OptionClass { Name = "Alarmzeit", Type = "Alarmzeit" }) }
        };
        var filledElement = new FilledElements { Value = FullFixedValues()!, DeactivateMandatory = true };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenDatumIsMissingEvenIfMandatoryIsDeactivated()
    {
        // The date stays required, even if the field was deactivated.
        var element = new Element
        {
            Name = "status",
            Mandatory = true,
            AbleToDeactivateMandatory = true,
            Options = new List<string> { JsonSerializer.Serialize(new OptionClass { Name = "Datum", Type = "Datum" }) }
        };
        var filledElement = new FilledElements { Value = FullFixedValues()!, DeactivateMandatory = true };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenStatus7IsMissingButAlarmzeitAndDatumAreFilledAndMandatoryIsDeactivated()
    {
        // Only status 7 is missing, and it is optional.
        var element = new Element
        {
            Name = "status",
            Mandatory = true,
            AbleToDeactivateMandatory = true,
            Options = new List<string>
            {
                JsonSerializer.Serialize(new OptionClass { Name = "Alarmzeit", Type = "Alarmzeit" }),
                JsonSerializer.Serialize(new OptionClass { Name = "Datum", Type = "Datum" }),
            }
        };
        var values = new List<string>
        {
            JsonSerializer.Serialize(new ValueClass { Type = "Alarmzeit", Value = "09:00" }),
            JsonSerializer.Serialize(new ValueClass { Type = "Datum", Value = "2026-02-07" }),
        };
        var fixedValues = FullFixedValues();
        fixedValues.RemoveAt(2);
        values.AddRange(fixedValues);
        var filledElement = new FilledElements { Value = values!, DeactivateMandatory = true };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenStatus3IsMissingAndFieldIsNotMandatoryAtAll()
    {
        // Everything is optional.
        var element = new Element { Name = "status", Mandatory = false, Options = null };
        var values = FullFixedValues();
        values.RemoveAt(0);
        var filledElement = new FilledElements { Value = values! };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenAnUnknownTypeIsPresent()
    {
        // Unknown type
        var element = new Element { Name = "status", Mandatory = false, Options = null };
        var values = FullFixedValues();
        values.Add(JsonSerializer.Serialize(new ValueClass { Type = "Foo", Value = "09:00" }));
        var filledElement = new FilledElements { Value = values! };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenAFixedStatusValueIsNotIso()
    {
        var element = new Element { Name = "status", Mandatory = false, Options = null };
        var filledElement = new FilledElements { Value = FullFixedValues(uebernehmen: "not-a-date")! };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenExtraOptionsAreValidIso()
    {
        var element = new Element
        {
            Name = "status",
            Mandatory = false,
            Options = new List<string>
            {
                JsonSerializer.Serialize(new OptionClass { Name = "Alarmzeit", Type = "Alarmzeit" }),
                JsonSerializer.Serialize(new OptionClass { Name = "Datum", Type = "Datum" }),
            }
        };
        // First the extra fields, then the five status times
        var values = new List<string>
        {
            JsonSerializer.Serialize(new ValueClass { Type = "Alarmzeit", Value = "2026-02-07T09:45:00+01:00" }),
            JsonSerializer.Serialize(new ValueClass { Type = "Datum", Value = "2026-02-07" }),
        };
        values.AddRange(FullFixedValues());
        var filledElement = new FilledElements { Value = values! };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenMandatoryAndAFixedStatusIsEmpty()
    {
        // All five status times are required.
        var element = new Element { Name = "status", Mandatory = true, Options = null };
        var filledElement = new FilledElements { Value = FullFixedValues(zielort: "")! };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenMandatoryAndAnAdminSelectedExtraOptionIsEmpty()
    {
        // The alarm time is also required if the template contains it.
        var element = new Element
        {
            Name = "status",
            Mandatory = true,
            Options = new List<string> { JsonSerializer.Serialize(new OptionClass { Name = "Alarmzeit", Type = "Alarmzeit" }) }
        };
        var values = new List<string> { JsonSerializer.Serialize(new ValueClass { Type = "Alarmzeit", Value = "" }) };
        values.AddRange(FullFixedValues());
        var filledElement = new FilledElements { Value = values! };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenMandatoryAndAllValuesIncludingExtrasAreFilled()
    {
        var element = new Element
        {
            Name = "status",
            Mandatory = true,
            Options = new List<string>
            {
                JsonSerializer.Serialize(new OptionClass { Name = "Alarmzeit", Type = "Alarmzeit" }),
                JsonSerializer.Serialize(new OptionClass { Name = "Datum", Type = "Datum" }),
            }
        };
        // First the extra fields, then the five status times
        var values = new List<string>
        {
            JsonSerializer.Serialize(new ValueClass { Type = "Alarmzeit", Value = "2026-02-07T09:45:00+01:00" }),
            JsonSerializer.Serialize(new ValueClass { Type = "Datum", Value = "2026-02-07" }),
        };
        values.AddRange(FullFixedValues());
        var filledElement = new FilledElements { Value = values! };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenAStatusTypeIsDuplicatedAndAnotherIsMissing()
    {
        // Status 3 is missing and status 4 exists twice.
        var element = new Element { Name = "status", Mandatory = false, Options = null };
        var values = FullFixedValues();
        values[0] = JsonSerializer.Serialize(new ValueClass { Type = "Status4", Value = "2026-02-07T10:00:00+01:00" });
        var filledElement = new FilledElements { Value = values! };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenOnlyDatumIsEnabled()
    {
        // Only the date as an extra field
        var element = new Element
        {
            Name = "status",
            Mandatory = false,
            Options = new List<string> { JsonSerializer.Serialize(new OptionClass { Name = "Datum", Type = "Datum" }) }
        };
        var values = new List<string> { JsonSerializer.Serialize(new ValueClass { Type = "Datum", Value = "2026-02-07" }) };
        values.AddRange(FullFixedValues());
        var filledElement = new FilledElements { Value = values! };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenOnlyAlarmzeitIsEnabled()
    {
        // Only the alarm time as an extra field
        var element = new Element
        {
            Name = "status",
            Mandatory = false,
            Options = new List<string> { JsonSerializer.Serialize(new OptionClass { Name = "Alarmzeit", Type = "Alarmzeit" }) }
        };
        var values = new List<string> { JsonSerializer.Serialize(new ValueClass { Type = "Alarmzeit", Value = "09:00" }) };
        values.AddRange(FullFixedValues());
        var filledElement = new FilledElements { Value = values! };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_RegardlessOfOrderInValueArray()
    {
        // The order of the values does not matter.
        var element = new Element
        {
            Name = "status",
            Mandatory = false,
            Options = new List<string> { JsonSerializer.Serialize(new OptionClass { Name = "Datum", Type = "Datum" }) }
        };
        var values = FullFixedValues();
        values.Add(JsonSerializer.Serialize(new ValueClass { Type = "Datum", Value = "2026-02-07" }));
        var filledElement = new FilledElements { Value = values! };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenAlarmzeitStatus3AndStatus4ShareTheSameTime()
    {
        // Several times can be the same.
        var element = new Element
        {
            Name = "status",
            Mandatory = false,
            Options = new List<string> { JsonSerializer.Serialize(new OptionClass { Name = "Alarmzeit", Type = "Alarmzeit" }) }
        };
        var values = new List<string> { JsonSerializer.Serialize(new ValueClass { Type = "Alarmzeit", Value = "09:00" }) };
        values.AddRange(FullFixedValues(uebernehmen: "09:00", einsatzort: "09:00", transport: "10:05", zielort: "10:30", einsatzende: "10:30"));
        var filledElement = new FilledElements { Value = values! };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenStatus8AndEinsatzendeShareTheSameTime()
    {
        // The arrival can also be the end of the mission.
        var element = new Element { Name = "status", Mandatory = false, Options = null };
        var values = FullFixedValues(uebernehmen: "09:00", einsatzort: "09:15", transport: "09:30", zielort: "10:00", einsatzende: "10:00");
        var filledElement = new FilledElements { Value = values! };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenStatus4AndStatus7HaveTheSameTime()
    {
        // Any two times can be the same.
        var element = new Element { Name = "status", Mandatory = false, Options = null };
        var values = FullFixedValues(uebernehmen: "09:00", einsatzort: "09:15", transport: "09:15", zielort: "10:00", einsatzende: "10:30");
        var filledElement = new FilledElements { Value = values! };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenStatus7AndStatus8HaveTheSameTime()
    {
        // Any two times can be the same.
        var element = new Element { Name = "status", Mandatory = false, Options = null };
        var values = FullFixedValues(uebernehmen: "09:00", einsatzort: "09:15", transport: "09:30", zielort: "09:30", einsatzende: "10:30");
        var filledElement = new FilledElements { Value = values! };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_RegardlessOfTimeOrder()
    {
        // The order of the times is not checked, only their format.
        var element = new Element { Name = "status", Mandatory = false, Options = null };
        var values = FullFixedValues(uebernehmen: "10:00", einsatzort: "09:00", transport: "23:55", zielort: "00:17", einsatzende: "05:00");
        var filledElement = new FilledElements { Value = values! };
        var field = new StatusTimes(element, filledElement, null);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }
}
