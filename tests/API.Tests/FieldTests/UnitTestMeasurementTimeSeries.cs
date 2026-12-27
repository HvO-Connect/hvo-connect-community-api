using System.Text.Json;
using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestMeasurementTimeSeries
{
    private static string Entry(string timestamp, string type, string value) =>
        JsonSerializer.Serialize(new MeasurementTimeSeriesEntry
        {
            Timestamp = System.DateTime.Parse(timestamp),
            Type = type,
            Value = value
        });

    private static string Opt(string name, string type) =>
        JsonSerializer.Serialize(new OptionClass { Name = name, Type = type });

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenOptionsAreNull()
    {
        var field = new MeasurementTimeSeries(new Element { Name = "Test", Options = null }, null, null);
        Assert.False(field.ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenNameIsEmpty()
    {
        var element = new Element
        {
            Name = "",
            Options = [Opt("HF", "Heartrate")]
        };
        Assert.False(new MeasurementTimeSeries(element, null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenTypeIsNotAllowed()
    {
        var element = new Element
        {
            Name = "Verlauf",
            Options = [Opt("Unbekannt", "UnknownType")]
        };
        Assert.False(new MeasurementTimeSeries(element, null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenOptionsContainValidTypes()
    {
        var element = new Element
        {
            Name = "Verlauf",
            Options =
            [
                Opt("Herzfrequenz", "Heartrate"),
                Opt("SPO2", "SPO2")
            ]
        };
        Assert.True(new MeasurementTimeSeries(element, null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        var element = new Element { Name = "Verlauf", Options = [Opt("HF", "Heartrate")] };
        Assert.False(new MeasurementTimeSeries(element, null, null).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenAllValuesEmptyAndNotMandatory()
    {
        var element = new Element { Name = "Verlauf", Mandatory = false, Options = [Opt("HF", "Heartrate")] };
        var filled = new FilledElements { Value = [" "] };
        Assert.True(new MeasurementTimeSeries(element, filled, null).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenAllValuesEmptyAndMandatory()
    {
        var element = new Element { Name = "Verlauf", Mandatory = true, Options = [Opt("HF", "Heartrate")] };
        var filled = new FilledElements { Value = [" "] };
        Assert.False(new MeasurementTimeSeries(element, filled, null).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenAllValuesEmptyAndDraft()
    {
        var element = new Element { Name = "Verlauf", Mandatory = true, Options = [Opt("HF", "Heartrate")] };
        var filled = new FilledElements { Value = [" "] };
        Assert.True(new MeasurementTimeSeries(element, filled, true).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenEntriesAreValid()
    {
        var element = new Element
        {
            Name = "Verlauf",
            Mandatory = true,
            Options = [Opt("Herzfrequenz", "Heartrate"), Opt("SPO2", "SPO2")]
        };
        var filled = new FilledElements
        {
            Value =
            [
                Entry("2025-01-15T14:00:00Z", "Heartrate", "80"),
                Entry("2025-01-15T14:05:00Z", "Heartrate", "85"),
                Entry("2025-01-15T14:00:00Z", "SPO2", "98"),
                Entry("2025-01-15T14:05:00Z", "SPO2", "97")
            ]
        };
        Assert.True(new MeasurementTimeSeries(element, filled, null).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenTypeNotInOptions()
    {
        var element = new Element
        {
            Name = "Verlauf",
            Options = [Opt("Herzfrequenz", "Heartrate")]
        };
        var filled = new FilledElements
        {
            Value = [Entry("2025-01-15T14:00:00Z", "Temperature", "36.5")]
        };
        Assert.False(new MeasurementTimeSeries(element, filled, null).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenValueFailsRegex()
    {
        var element = new Element
        {
            Name = "Verlauf",
            Options = [Opt("Herzfrequenz", "Heartrate")]
        };
        var filled = new FilledElements
        {
            Value = [Entry("2025-01-15T14:00:00Z", "Heartrate", "999")]
        };
        Assert.False(new MeasurementTimeSeries(element, filled, null).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenValueIsEmpty()
    {
        var element = new Element
        {
            Name = "Verlauf",
            Options = [Opt("Herzfrequenz", "Heartrate")]
        };
        var filled = new FilledElements
        {
            Value = [Entry("2025-01-15T14:00:00Z", "Heartrate", "")]
        };
        Assert.False(new MeasurementTimeSeries(element, filled, null).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenMandatoryDeactivated()
    {
        var element = new Element
        {
            Name = "Verlauf",
            Mandatory = true,
            AbleToDeactivateMandatory = true,
            Options = [Opt("HF", "Heartrate")]
        };
        var filled = new FilledElements { Value = [" "], DeactivateMandatory = true };
        Assert.True(new MeasurementTimeSeries(element, filled, null).ValidateFilledElements());
    }
}
