using System.Text.Json;
using HVO.Domain;
using HVO.Fields;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace API.Tests.FieldTests;

public class UnitTestBloodGas
{
    private const string Time = "2026-09-28T08:30:00";

    private static string ParameterOption(string name, string? unit = null) =>
        JsonSerializer.Serialize(new { Type = "Parameter", Name = name, Unit = unit });

    private static Element TemplateWith(bool mandatory = false, List<string>? options = null) =>
        new() { Name = "Blutgasanalyse", Mandatory = mandatory, Options = options };

    private static string Entry(params (string Key, object? Value)[] values) =>
        JsonSerializer.Serialize(values.ToDictionary(v => v.Key, v => v.Value));

    // A valid sample with the given values
    private static string Sample(params (string Key, object? Value)[] values) =>
        Entry([("timestamp", Time), ("sampleType", "arterial"), .. values]);

    private static bool IsValid(Element element, bool? draft = null, params string?[] values) =>
        new BloodGas(element, new FilledElements { Value = values.ToList() }, draft).ValidateFilledElements();

    private static bool IsValidSample(params (string Key, object? Value)[] values) =>
        IsValid(TemplateWith(), null, Sample(values));

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WithoutOptions()
    {
        Assert.True(new BloodGas(TemplateWith(), null, null).ValidateTemplate());
        Assert.True(new BloodGas(TemplateWith(options: []), null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_ForSelectionWithPreselectedUnits()
    {
        var options = new List<string> { ParameterOption("ph"), ParameterOption("po2", "kPa"), ParameterOption("glucose", "MMOL/L") };
        Assert.True(new BloodGas(TemplateWith(options: options), null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenNameIsEmpty()
    {
        Assert.False(new BloodGas(new Element { Name = " " }, null, null).ValidateTemplate());
    }

    [Theory]
    [InlineData("{\"Type\":\"Parameter\",\"Name\":\"horovitz\"}")] // Unknown parameter
    [InlineData("{\"Type\":\"Parameter\",\"Name\":\"po2\",\"Unit\":\"bar\"}")] // Wrong unit
    [InlineData("{\"Type\":\"Parameter\",\"Name\":\"ph\",\"Unit\":\"mmHg\"}")]
    [InlineData("{\"Type\":\"Mode\",\"Name\":\"ph\"}")]
    [InlineData("{\"Type\":\"Parameter\"}")]
    [InlineData("")]
    [InlineData("{not json")]
    public void ValidateTemplate_ShouldReturnFalse_ForInvalidOption(string option)
    {
        Assert.False(new BloodGas(TemplateWith(options: [option]), null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenParameterIsListedTwice()
    {
        var options = new List<string> { ParameterOption("po2", "mmHg"), ParameterOption("PO2", "kPa") };
        Assert.False(new BloodGas(TemplateWith(options: options), null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        Assert.False(new BloodGas(TemplateWith(), null, null).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_HandlesEmptyValueLikeOtherFields()
    {
        Assert.True(IsValid(TemplateWith(), null, ""));
        Assert.False(IsValid(TemplateWith(mandatory: true), null, ""));
        Assert.True(IsValid(TemplateWith(mandatory: true), draft: true, ""));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_ForMinimalSample()
    {
        Assert.True(IsValidSample(("ph", "7,354")));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_ForFullSample()
    {
        Assert.True(IsValidSample(
            ("oxygenDelivery", "highFlow"), ("temperature", "33,5"), ("temperatureCorrected", true), ("fio2", "40"),
            ("o2Flow", "8"), ("ph", "7.312"), ("pco2", "45,2"), ("pco2Unit", "mmHg"), ("po2", "12,1"), ("po2Unit", "kPa"),
            ("hco3", "22,4"), ("hco3Std", "23"), ("tco2", "24"), ("beB", "-2,1"), ("beEcf", "+1,4"), ("anionGap", "12"),
            ("so2", "97"), ("o2hb", "95,2"), ("hhb", "2,1"), ("cohb", "1,2"), ("methb", "0,8"), ("hbf", "72"),
            ("hb", "8,9"), ("hbUnit", "mmol/l"), ("hct", "43"), ("na", "139"), ("k", "4,12"), ("cl", "104"), ("ica", "1,15"),
            ("glucose", "5,6"), ("glucoseUnit", "mmol/l"), ("lactate", "1,8"), ("lactateUnit", "mmol/l"),
            ("bilirubin", "210"), ("bilirubinUnit", "µmol/l"), ("creatinine", "0,85"), ("creatinineUnit", "mg/dl"),
            ("urea", "32"), ("ureaUnit", "mg/dl"), ("bun", "15")));
    }

    [Theory]
    [InlineData(null, "arterial")]
    [InlineData("gestern", "arterial")]
    [InlineData(Time, null)]
    [InlineData(Time, "")]
    [InlineData(Time, "cordBlood")]
    public void ValidateFilledElements_RequiresTimestampAndKnownSampleType(string? timestamp, string? sampleType)
    {
        Assert.False(IsValid(TemplateWith(), null, Entry(("timestamp", timestamp), ("sampleType", sampleType), ("ph", "7,35"))));
    }

    [Theory]
    [InlineData("arterial")]
    [InlineData("capillary")]
    [InlineData("umbilicalArterial")]
    [InlineData("ecmoPreOxygenator")]
    [InlineData("ECMOPOSTOXYGENATOR")]
    public void ValidateFilledElements_AcceptsEverySampleType(string sampleType)
    {
        Assert.True(IsValid(TemplateWith(), null, Entry(("timestamp", Time), ("sampleType", sampleType), ("ph", "7,35"))));
    }

    [Theory]
    [InlineData("roomAir", true)]
    [InlineData("nonRebreather", true)]
    [InlineData("invasive", true)]
    [InlineData("", true)]
    [InlineData("tent", false)]
    public void ValidateFilledElements_ValidatesOxygenDelivery(string delivery, bool expected)
    {
        Assert.Equal(expected, IsValidSample(("oxygenDelivery", delivery), ("ph", "7,35")));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenOnlyContextValuesAreSet()
    {
        // At least one measured value is needed.
        Assert.False(IsValidSample(("temperature", "36,8"), ("fio2", "21")));
        Assert.False(IsValidSample());
    }

    [Fact]
    public void ValidateFilledElements_TemperatureCorrected_RequiresTemperature()
    {
        Assert.False(IsValidSample(("temperatureCorrected", true), ("ph", "7,35")));
        Assert.True(IsValidSample(("temperatureCorrected", true), ("temperature", "33,5"), ("ph", "7,35")));
        Assert.True(IsValidSample(("temperatureCorrected", false), ("ph", "7,35")));
        Assert.False(IsValidSample(("temperatureCorrected", "true"), ("temperature", "33,5"), ("ph", "7,35")));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_ForParameterNotOfferedByTemplate()
    {
        var template = TemplateWith(options: [ParameterOption("ph"), ParameterOption("po2", "kPa")]);

        Assert.True(IsValid(template, null, Sample(("ph", "7,35"), ("po2", "10,2"), ("po2Unit", "kPa"))));
        Assert.False(IsValid(template, null, Sample(("ph", "7,35"), ("lactate", "2,1"), ("lactateUnit", "mmol/l"))));
        Assert.False(IsValid(template, null, Sample(("ph", "7,35"), ("lactateUnit", "mmol/l")))); // This parameter is not offered
    }

    [Fact]
    public void ValidateFilledElements_TemplateUnitIsOnlyAPreselection()
    {
        // The template suggests kPa, but the user selected mmHg.
        var template = TemplateWith(options: [ParameterOption("po2", "kPa")]);
        Assert.True(IsValid(template, null, Sample(("po2", "85"), ("po2Unit", "mmHg"))));
    }

    [Theory]
    [InlineData("po2", "85", null, false)]    // Two units, so one must be selected
    [InlineData("po2", "85", "mmHg", true)]
    [InlineData("po2", "85", "MMHG", true)]
    [InlineData("po2", "85", "Torr", false)]
    [InlineData("hco3", "24", null, true)]     // Only one unit, so it is optional
    [InlineData("hco3", "24", "mmol/l", true)]
    [InlineData("hco3", "24", "mg/dl", false)]
    [InlineData("ph", "7,35", "", true)]       // Nothing entered
    public void ValidateFilledElements_ValidatesUnits(string key, string value, string? unit, bool expected)
    {
        Assert.Equal(expected, IsValidSample((key, value), ($"{key}Unit", unit)));
    }

    [Fact]
    public void ValidateFilledElements_AcceptsUnitWithoutValue_ButOnlyAValidOne()
    {
        Assert.True(IsValidSample(("ph", "7,35"), ("po2Unit", "kPa")));
        Assert.False(IsValidSample(("ph", "7,35"), ("po2Unit", "psi")));
    }

    [Theory]
    // ABL 6.3 to 8.0, i-STAT up to 8.2
    [InlineData("ph", null, "6,000", true)]
    [InlineData("ph", null, "7.354", true)]
    [InlineData("ph", null, "8,5", true)]
    [InlineData("ph", null, "8,500", true)]
    [InlineData("ph", null, "8,501", false)]
    [InlineData("ph", null, "5,99", false)]
    [InlineData("ph", null, "7,3541", false)]
    [InlineData("ph", null, ">7.850", true)] // Outside the range of the ABL
    [InlineData("pco2", "mmHg", "250", true)]
    [InlineData("pco2", "mmHg", "300", true)]
    [InlineData("pco2", "mmHg", "300,1", false)]
    [InlineData("pco2", "kPa", "33,3", true)]
    [InlineData("pco2", "kPa", "40,5", false)]
    [InlineData("po2", "mmHg", "800", true)]
    [InlineData("po2", "mmHg", "1000", true)]
    [InlineData("po2", "mmHg", "1001", false)]
    [InlineData("po2", "kPa", "107", true)]
    [InlineData("po2", "kPa", "135,01", false)]
    [InlineData("po2", "mmHg", "85,33", true)]
    [InlineData("po2", "mmHg", "85,333", false)]
    // The only values that can be negative
    [InlineData("beEcf", null, "-30", true)]
    [InlineData("beEcf", null, "-50", true)]
    [InlineData("beEcf", null, "-50,1", false)]
    [InlineData("beB", null, "+12,5", true)]
    [InlineData("beB", null, "<-30", true)] // Outside the range of the i-STAT
    [InlineData("anionGap", null, "-30", true)]
    [InlineData("anionGap", null, "-31", false)]
    [InlineData("anionGap", null, "100", true)]
    [InlineData("lactate", "mmol/l", "-0,1", false)]
    [InlineData("hco3", null, "-1", false)]
    [InlineData("so2", null, "100", true)]
    [InlineData("so2", null, "100,5", false)]
    [InlineData("cohb", null, "0", true)]
    [InlineData("hb", "g/dl", "27,7", true)]
    [InlineData("hb", "g/dl", "30,1", false)]
    [InlineData("hb", "g/l", "277", true)]
    [InlineData("hb", "mmol/l", "17,2", true)]
    [InlineData("hb", "mmol/l", "20,5", false)]
    [InlineData("na", null, "95", true)]
    [InlineData("na", null, "250", true)]
    [InlineData("na", null, "49", false)]
    [InlineData("na", null, "14", false)] // Typing error for 140
    [InlineData("k", null, "25", true)]
    [InlineData("k", null, "0,5", true)]
    [InlineData("k", null, "41", false)]
    [InlineData("cl", null, "40", true)]
    [InlineData("cl", null, "19", false)]
    [InlineData("ica", null, "0,1", true)]
    [InlineData("ica", null, "9,99", true)]
    [InlineData("ica", null, "11", false)]
    [InlineData("glucose", "mg/dl", "1081", true)]
    [InlineData("glucose", "mg/dl", "1101", false)]
    [InlineData("glucose", "mmol/l", "60", true)]
    [InlineData("glucose", "mmol/l", "61,5", false)]
    [InlineData("lactate", "mmol/l", "31", true)]
    [InlineData("lactate", "mmol/l", ">20.00", true)] // Largest value of the i-STAT
    [InlineData("lactate", "mmol/l", "<0,30", true)]
    [InlineData("lactate", "mmol/l", "36", false)]
    [InlineData("lactate", "mg/dl", "279", true)]
    [InlineData("bilirubin", "mg/dl", "58,5", true)]
    [InlineData("bilirubin", "µmol/l", "1000", true)]
    [InlineData("bilirubin", "µmol/l", "1001", false)]
    [InlineData("creatinine", "µmol/l", "1800", true)]
    [InlineData("creatinine", "mg/dl", "20", true)]
    [InlineData("creatinine", "mg/dl", "26", false)]
    [InlineData("urea", "mg/dl", "300", true)]
    [InlineData("urea", "mmol/l", "50", true)]
    [InlineData("bun", null, "140", true)]
    [InlineData("bun", null, "151", false)]
    [InlineData("na", null, "abc", false)]
    [InlineData("na", null, "1 40", false)]
    [InlineData("na", null, "<>140", false)]
    [InlineData("na", null, "140\n", true)]
    public void ValidateFilledElements_Bounds(string key, string? unit, string value, bool expected)
    {
        Assert.Equal(expected, IsValidSample((key, value), ($"{key}Unit", unit)));
    }

    [Theory]
    [InlineData("temperature", "33,5", true)]  // Cooled newborn
    [InlineData("temperature", "15", true)]    // ABL allows 15 to 45 °C
    [InlineData("temperature", "9", false)]
    [InlineData("temperature", "45,1", false)]
    [InlineData("temperature", ">36", false)]  // Entered by hand, so without a sign
    [InlineData("fio2", "21", true)]
    [InlineData("fio2", "100", true)]
    [InlineData("fio2", "20", false)]
    [InlineData("o2Flow", "0,25", true)]       // Newborn
    [InlineData("o2Flow", "60", true)]         // High flow
    [InlineData("o2Flow", "81", false)]
    public void ValidateFilledElements_ContextBounds(string key, string value, bool expected)
    {
        Assert.Equal(expected, IsValidSample((key, value), ("ph", "7,35")));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_ForDuplicateKeys()
    {
        // "po2" and "pO2" are the same parameter.
        const string raw = "{\"timestamp\":\"2026-09-28T08:30:00\",\"sampleType\":\"arterial\",\"po2\":\"85\",\"pO2\":\"95\",\"po2Unit\":\"mmHg\"}";
        Assert.False(IsValid(TemplateWith(), null, raw));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_ForUnknownKey()
    {
        Assert.False(IsValidSample(("ph", "7,35"), ("horovitz", "300")));
        Assert.False(IsValidSample(("ph", "7,35"), ("horovitzUnit", "mmHg")));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenNumberIsNotAString()
    {
        Assert.False(IsValidSample(("ph", 7.35)));
    }

    [Fact]
    public void ValidateFilledElements_IgnoresNullAndEmptyValues()
    {
        Assert.True(IsValidSample(("ph", "7,35"), ("po2", ""), ("po2Unit", null), ("lactate", null), ("oxygenDelivery", null)));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("\"ph\"")]
    [InlineData("{not json")]
    public void ValidateFilledElements_ShouldReturnFalse_WhenEntryIsNotAJsonObject(string raw)
    {
        Assert.False(IsValid(TemplateWith(), null, raw));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenOneOfSeveralEntriesIsInvalid()
    {
        Assert.False(IsValid(TemplateWith(), null, Sample(("ph", "7,35")), Sample(("ph", "9,1"))));
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("ru-RU")]
    public void Compose_RendersWithoutError(string language)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        // Two table blocks with different units, a corrected sample and an unknown old type
        var values = Enumerable.Range(0, 8)
            .Select(i => Entry(("timestamp", $"2026-09-28T{8 + i:00}:00:00"), ("sampleType", i == 7 ? "legacyType" : "arterial"),
                ("po2", "85"), ("po2Unit", i % 2 == 0 ? "mmHg" : "kPa"), ("ph", "7,35"), ("lactate", i == 3 ? ">20.00" : "2,1"),
                ("lactateUnit", "mmol/l"), ("beEcf", "-4,2")))
            .Append(Sample(("oxygenDelivery", "nasalCannula"), ("o2Flow", "2"), ("temperature", "33,5"), ("temperatureCorrected", true),
                ("pco2", "5,9"), ("pco2Unit", "kPa"), ("bilirubin", "14,2"), ("bilirubinUnit", "mg/dl")))
            .Cast<string?>()
            .ToList();

        var field = new BloodGas(TemplateWith(), new FilledElements { Value = values }, null) { Language = language };

        var pdf = Document.Create(doc => doc.Page(page => page.Content().Element(c => field.Compose(c, Colors.Black))))
            .GeneratePdf();

        Assert.NotEmpty(pdf);
    }
}
