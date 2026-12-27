using System.Text.Json;
using HVO.Domain;
using HVO.Fields;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace API.Tests.FieldTests;

public class UnitTestGlasgowComaScale
{
    // Same format as in the app
    private static string Entry(string? timestamp, string eye, string verbal, string motor) =>
        JsonSerializer.Serialize(new { timestamp, eye, verbal, motor });

    private static Element ElementWith(bool mandatory = false, string name = "GCS-Verlauf") =>
        new() { Name = name, Mandatory = mandatory };

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenNameIsEmpty()
    {
        Assert.False(new GlasgowComaScale(ElementWith(name: ""), null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WithoutOptions()
    {
        Assert.True(new GlasgowComaScale(ElementWith(), null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        Assert.False(new GlasgowComaScale(ElementWith(), null, null).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenEmptyAndNotMandatory()
    {
        var filled = new FilledElements { Value = [" "] };
        Assert.True(new GlasgowComaScale(ElementWith(mandatory: false), filled, null).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenEmptyAndMandatory()
    {
        var filled = new FilledElements { Value = [" "] };
        Assert.False(new GlasgowComaScale(ElementWith(mandatory: true), filled, null).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenEmptyAndMandatoryButDraft()
    {
        var filled = new FilledElements { Value = [" "] };
        Assert.True(new GlasgowComaScale(ElementWith(mandatory: true), filled, true).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenEmptyAndMandatoryDeactivated()
    {
        var element = new Element { Name = "GCS", Mandatory = true, AbleToDeactivateMandatory = true };
        var filled = new FilledElements { Value = [" "], DeactivateMandatory = true };
        Assert.True(new GlasgowComaScale(element, filled, null).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_ForValidSeries()
    {
        var filled = new FilledElements
        {
            Value =
            [
                Entry("2026-09-26T14:00:00", "4", "5", "6"),
                Entry("2026-09-26T14:30:00", "1", "1", "1")
            ]
        };
        Assert.True(new GlasgowComaScale(ElementWith(mandatory: true), filled, null).ValidateFilledElements());
    }

    [Theory]
    [InlineData("C", "4", "5")] // Eyes closed
    [InlineData("3", "T", "5")] // Intubated
    [InlineData("C", "T", "5")] // Both
    [InlineData("c", "t", "5")] // Lower case
    public void ValidateFilledElements_ShouldReturnTrue_ForNotAssessableNotation(string eye, string verbal, string motor)
    {
        var filled = new FilledElements { Value = [Entry("2026-09-26T14:00:00", eye, verbal, motor)] };
        Assert.True(new GlasgowComaScale(ElementWith(), filled, null).ValidateFilledElements());
    }

    [Theory]
    [InlineData("0", "5", "6")] // Eyes too low
    [InlineData("5", "5", "6")] // Eyes too high
    [InlineData("T", "5", "6")] // "T" only for the verbal response
    [InlineData("4", "0", "6")] // Verbal too low
    [InlineData("4", "6", "6")] // Verbal too high
    [InlineData("4", "C", "6")] // "C" only for the eyes
    [InlineData("4", "5", "0")] // Motor too low
    [InlineData("4", "5", "7")] // Motor too high
    [InlineData("4", "5", "T")] // Motor can always be assessed
    [InlineData("4", "5", "C")]
    [InlineData("", "5", "6")]  // Not complete
    [InlineData("4", "", "6")]
    [InlineData("4", "5", "")]
    public void ValidateFilledElements_ShouldReturnFalse_ForInvalidComponent(string eye, string verbal, string motor)
    {
        var filled = new FilledElements { Value = [Entry("2026-09-26T14:00:00", eye, verbal, motor)] };
        Assert.False(new GlasgowComaScale(ElementWith(), filled, null).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenOneOfSeveralEntriesIsInvalid()
    {
        var filled = new FilledElements
        {
            Value =
            [
                Entry("2026-09-26T14:00:00", "4", "5", "6"),
                Entry("2026-09-26T14:30:00", "4", "5", "9")
            ]
        };
        Assert.False(new GlasgowComaScale(ElementWith(), filled, null).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenTimestampMissing()
    {
        var filled = new FilledElements { Value = [Entry(null, "4", "5", "6")] };
        Assert.False(new GlasgowComaScale(ElementWith(), filled, null).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenJsonIsMalformed()
    {
        var filled = new FilledElements { Value = ["{not json"] };
        Assert.False(new GlasgowComaScale(ElementWith(), filled, null).ValidateFilledElements());
    }

    [Theory]
    [InlineData("4", "5", "6", 15, "15")]
    [InlineData("1", "1", "1", 3, "3")]
    [InlineData("3", "T", "5", 8, "8T")]
    [InlineData("C", "4", "5", 9, "9C")]
    [InlineData("C", "T", "5", 5, "5CT")]
    [InlineData("c", "t", "5", 5, "5CT")]
    public void GcsEntry_ComputesSumAndNotation_IgnoringNotAssessableComponents(
        string eye, string verbal, string motor, int expectedSum, string expectedNotation)
    {
        var entry = new GcsEntry { Timestamp = new DateTime(2026, 9, 26, 14, 0, 0), Eye = eye, Verbal = verbal, Motor = motor };

        Assert.Equal(expectedSum, entry.ScoredSum());
        Assert.Equal(expectedNotation, entry.FormatTotal());
    }

    [Theory]
    [InlineData(1)] // With one entry, the time range is zero
    [InlineData(3)]
    public void Compose_RendersWithoutError(int entryCount)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        var values = Enumerable.Range(0, entryCount)
            .Select(i => (string?)Entry($"2026-09-26T14:{i * 15:00}:00", i == 1 ? "C" : "4", i == 2 ? "T" : "5", "6"))
            .ToList();
        var field = new GlasgowComaScale(ElementWith(), new FilledElements { Value = values }, null) { Language = "de-DE" };

        var pdf = Document.Create(doc => doc.Page(page => page.Content().Element(c => field.Compose(c, Colors.Black))))
            .GeneratePdf();

        Assert.NotEmpty(pdf);
    }
}
