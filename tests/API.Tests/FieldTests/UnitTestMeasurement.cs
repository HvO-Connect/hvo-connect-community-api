using System.Text.Json;
using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestMeasurement
{
    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenOptionsAreNull()
    {
        // Arrange
        var element = new Element { Options = null };
        var measurement = new Measurement(element, null, null);

        // Act
        var result = measurement.ValidateTemplate();

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenOptionsCountExceedsMeasurementCount()
    {
        // Arrange
        var element = new Element { Options = new List<string> { "Option1", "Option2", "Option3", "Option4", "Option5", "Option6", "Option7", "Option8", "Option9", "Option10", "Option11" } };
        var measurement = new Measurement(element, null, null);

        // Act
        var result = measurement.ValidateTemplate();

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenOptionsAreValid()
    {
        // Arrange
        var element = new Element { Name = "test1", Options = new List<string> { JsonSerializer.Serialize(new OptionClass { Type = "Heartrate" }) } };
        var measurement = new Measurement(element, null, null);

        // Act
        var result = measurement.ValidateTemplate();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        // Arrange
        var element = new Element();
        var measurement = new Measurement(element, null, null);

        // Act
        var result = measurement.ValidateFilledElements();

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenValueIsNullOrWhiteSpace()
    {
        // Arrange
        var element = new Element();
        var filledElement = new FilledElements { Value = new List<string> { " " } };
        var measurement = new Measurement(element, filledElement, null);

        // Act
        var result = measurement.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenValuesAreValid()
    {
        // Arrange
        var element = new Element { Options = new List<string> { JsonSerializer.Serialize(new OptionClass { Type = "Heartrate" }) } };
        var filledElement = new FilledElements { Value = new List<string> { JsonSerializer.Serialize(new ValueClass { Type = "Heartrate", Value = "80" }) } };
        var measurement = new Measurement(element, filledElement, null);

        // Act
        var result = measurement.ValidateFilledElements();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenValuesAreRegexInvalid()
    {
        // Arrange
        var element = new Element { Options = new List<string> { JsonSerializer.Serialize(new OptionClass { Type = "Heartrate" }) } };
        var filledElement = new FilledElements { Value = new List<string> { JsonSerializer.Serialize(new ValueClass { Type = "Heartrate", Value = "500" }) } };
        var measurement = new Measurement(element, filledElement, null);

        // Act
        var result = measurement.ValidateFilledElements();

        // Assert
        Assert.False(result);
    }
}
