using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestPerfusor
{
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenOptionsContainAllowedTypes()
    {
        var element = new Element
        {
            Name = "Perfusoren",
            ID = "perf-1",
            Type = "Perfusor",
            Options = new List<string>
            {
                "{\"Name\":\"Medikament\",\"Type\":\"Drug\"}",
                "{\"Name\":\"Rate\",\"Type\":\"Rate\"}",
                "{\"Name\":\"Einheit\",\"Type\":\"RateUnit\"}",
                "{\"Name\":\"Konz\",\"Type\":\"Concentration\"}",
                "{\"Name\":\"KonzEin\",\"Type\":\"ConcentrationUnit\"}",
                "{\"Name\":\"Vol\",\"Type\":\"Volume\"}",
                "{\"Name\":\"Start\",\"Type\":\"Start\"}",
                "{\"Name\":\"Stop\",\"Type\":\"Stop\"}"
            }
        };

        var field = new Perfusor(element, null, false);

        var result = field.ValidateTemplate();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_ForValidValues()
    {
        var element = new Element { Name = "Perfusoren", ID = "perf-1", Type = "Perfusor", Options = new List<string> { "{\"Name\":\"Medikament\",\"Type\":\"Drug\"}", "{\"Name\":\"Rate\",\"Type\":\"Rate\"}", "{\"Name\":\"Einheit\",\"Type\":\"RateUnit\"}", "{\"Name\":\"Konz\",\"Type\":\"Concentration\"}", "{\"Name\":\"KonzEin\",\"Type\":\"ConcentrationUnit\"}", "{\"Name\":\"Vol\",\"Type\":\"Volume\"}", "{\"Name\":\"Start\",\"Type\":\"Start\"}", "{\"Name\":\"Stop\",\"Type\":\"Stop\"}" } };

        var filled = new FilledElements
        {
            Value = new List<string?>
            {
                // Infusion
                "{\"Drug\":\"Norepinephrine\",\"Rate\":2.5,\"RateUnit\":\"ml/h\",\"Concentration\":0.1,\"ConcentrationUnit\":\"mg/ml\",\"Volume\":50,\"Start\":\"2026-03-17T12:00:00Z\",\"Stop\":\"2026-03-17T12:30:00Z\"}",
                // Bolus, the start is its time
                "{\"Bolus\":true,\"Drug\":\"Norepinephrine\",\"Concentration\":0.1,\"ConcentrationUnit\":\"mg/ml\",\"Volume\":5,\"Start\":\"2026-03-17T12:05:00Z\"}"
            }
        };

        var field = new Perfusor(element, filled, false);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_ForBolusMissingStart()
    {
        var element = new Element { Name = "Perfusoren", ID = "perf-1", Type = "Perfusor", Options = new List<string> { "{\"Name\":\"Medikament\",\"Type\":\"Drug\"}", "{\"Name\":\"Konz\",\"Type\":\"Concentration\"}", "{\"Name\":\"KonzEin\",\"Type\":\"ConcentrationUnit\"}", "{\"Name\":\"Vol\",\"Type\":\"Volume\"}", "{\"Name\":\"Start\",\"Type\":\"Start\"}" } };

        var filled = new FilledElements
        {
            Value = new List<string?>
            {
                "{\"Bolus\":true,\"Drug\":\"Norepinephrine\",\"Concentration\":0.1,\"ConcentrationUnit\":\"mg/ml\"}"
            }
        };

        var field = new Perfusor(element, filled, false);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_ForWrongValues_AndMandatory()
    {
        var element = new Element { Name = "Perfusoren", ID = "perf-1", Type = "Perfusor", Mandatory = true, Options = new List<string> { "{\"Name\":\"Medikament\",\"Type\":\"Drug\"}", "{\"Name\":\"Konz\",\"Type\":\"Concentration\"}", "{\"Name\":\"KonzEin\",\"Type\":\"ConcentrationUnit\"}", "{\"Name\":\"Vol\",\"Type\":\"Volume\"}", "{\"Name\":\"Start\",\"Type\":\"Start\"}" } };

        var filled = new FilledElements
        {
            Value = new List<string?>
            {
                // Infusion
                "{\"Drug\":\"Norepinephrine\",\"Rate\":2.5,\"RateUnit\":\"ml/h\",\"Concentration\":0.1,\"ConcentrationUnit\":\"mg/ml\",\"Start\":\"2026-03-17T12:00:00Z\",\"Stop\":\"2026-03-17T12:30:00Z\"}",
                // Bolus, the start is its time
                "{\"Bolus\":true,\"Drug\":\"Norepinephrine\",\"Concentration\":0.1,\"ConcentrationUnit\":\"mg/ml\",\"Volume\":5,\"Start\":\"2026-03-17T12:05:00Z\"}"
            }
        };

        var field = new Perfusor(element, filled, false);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_ForWrongValues_AndNotMandatory()
    {
        var element = new Element { Name = "Perfusoren", ID = "perf-1", Type = "Perfusor", Mandatory = false, Options = new List<string> { "{\"Name\":\"Medikament\",\"Type\":\"Drug\"}", "{\"Name\":\"Konz\",\"Type\":\"Concentration\"}", "{\"Name\":\"KonzEin\",\"Type\":\"ConcentrationUnit\"}", "{\"Name\":\"Vol\",\"Type\":\"Volume\"}", "{\"Name\":\"Start\",\"Type\":\"Start\"}" } };

        var filled = new FilledElements
        {
            Value = new List<string?>
            {
                // Infusion
                "{\"Drug\":\"Norepinephrine\",\"Rate\":2.5,\"RateUnit\":\"ml/h\",\"Concentration\":0.1,\"ConcentrationUnit\":\"mg/ml\",\"Start\":\"2026-03-17T12:00:00Z\",\"Stop\":\"2026-03-17T12:30:00Z\"}",
                // Bolus, the start is its time
                "{\"Bolus\":true,\"Drug\":\"Norepinephrine\",\"Concentration\":0.1,\"ConcentrationUnit\":\"mg/ml\",\"Volume\":5,\"Start\":\"2026-03-17T12:05:00Z\"}"
            }
        };

        var field = new Perfusor(element, filled, false);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenNoBolus_AndMandatory()
    {
        var element = new Element { Name = "Perfusoren", ID = "perf-1", Type = "Perfusor", Mandatory = true, Options = new List<string> { "{\"Name\":\"Medikament\",\"Type\":\"Drug\"}", "{\"Name\":\"Konz\",\"Type\":\"Concentration\"}", "{\"Name\":\"KonzEin\",\"Type\":\"ConcentrationUnit\"}", "{\"Name\":\"Vol\",\"Type\":\"Volume\"}", "{\"Name\":\"Start\",\"Type\":\"Start\"}" } };

        var filled = new FilledElements
        {
            Value = new List<string?>
            {
                // Infusion
                "{\"Drug\":\"Norepinephrine\",\"Rate\":2.5,\"RateUnit\":\"ml/h\",\"Concentration\":0.1,\"ConcentrationUnit\":\"mg/ml\",\"Start\":\"2026-03-17T12:00:00Z\",\"Stop\":\"2026-03-17T12:30:00Z\"}",
            }
        };

        var field = new Perfusor(element, filled, false);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }
}
