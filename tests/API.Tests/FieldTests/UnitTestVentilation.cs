using System.Text.Json;
using HVO.Domain;
using HVO.Fields;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace API.Tests.FieldTests;

public class UnitTestVentilation
{
    private const string Timestamp = "2026-09-26T14:30:00";

    private static string Mode(string name, params string[] parameters) =>
        JsonSerializer.Serialize(new { Type = "Mode", Name = name, Parameters = parameters });

    private static Element TemplateWith(bool mandatory, params string[] options) =>
        new() { Name = "Beatmung", Mandatory = mandatory, Options = options.ToList() };

    // A mode can only have one of the two Pinsp values, so two modes are needed to cover all parameters.
    private static readonly string[] AllButDeltaPinsp = VentilationParameters.All
        .Select(p => p.Key)
        .Where(k => k != VentilationParameters.DeltaPinsp)
        .ToArray();

    private static Element StandardTemplate(bool mandatory = false) =>
        TemplateWith(mandatory,
            Mode("ALL", AllButDeltaPinsp),
            Mode("PCV+", "af", "ie", "fio2", "peep", "deltaPinsp", "pmax"));

    private static string Entry(string mode, params (string Key, string? Value)[] values)
    {
        var entry = new Dictionary<string, object?> { ["timestamp"] = Timestamp, ["mode"] = mode };
        foreach (var (key, value) in values) entry[key] = value;
        return JsonSerializer.Serialize(entry);
    }

    private static bool IsValid(Element element, bool? draft = null, params string?[] values) =>
        new Ventilation(element, new FilledElements { Value = values.ToList() }, draft).ValidateFilledElements();

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_ForValidModes_EvenWithPinspAndDeltaPinspInDifferentModes()
    {
        Assert.True(new Ventilation(StandardTemplate(), null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WithCaseInsensitiveParameterKeys()
    {
        var element = TemplateWith(false, Mode("PCV+", "AF", "DeltaPinsp", "FIO2"));
        Assert.True(new Ventilation(element, null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenNameIsEmpty()
    {
        var element = StandardTemplate();
        element.Name = " ";
        Assert.False(new Ventilation(element, null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenOptionsAreNull()
    {
        var element = new Element { Name = "Beatmung", Options = null };
        Assert.False(new Ventilation(element, null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenNoModeIsDefined()
    {
        Assert.False(new Ventilation(TemplateWith(false), null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenOptionTypeIsNotMode()
    {
        var option = JsonSerializer.Serialize(new { Type = "PressureUnit", Name = "mbar", Parameters = new[] { "af" } });
        Assert.False(new Ventilation(TemplateWith(false, option), null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenModeNameIsEmpty()
    {
        Assert.False(new Ventilation(TemplateWith(false, Mode(" ", "af")), null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenModeHasNoParameters()
    {
        Assert.False(new Ventilation(TemplateWith(false, Mode("CPAP")), null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenParametersAreMissing()
    {
        var option = JsonSerializer.Serialize(new { Type = "Mode", Name = "CPAP" });
        Assert.False(new Ventilation(TemplateWith(false, option), null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenParameterIsUnknown()
    {
        Assert.False(new Ventilation(TemplateWith(false, Mode("PCV+", "af", "trigger")), null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenParameterIsListedTwice()
    {
        Assert.False(new Ventilation(TemplateWith(false, Mode("PCV+", "af", "AF")), null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenModeNamesAreDuplicated()
    {
        var element = TemplateWith(false, Mode("BIPAP", "af"), Mode(" bipap ", "peep"));
        Assert.False(new Ventilation(element, null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenModeHasPinspAndDeltaPinsp()
    {
        var element = TemplateWith(false, Mode("PCV+", "peep", "pinsp", "deltaPinsp"));
        Assert.False(new Ventilation(element, null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenOptionIsMalformed()
    {
        Assert.False(new Ventilation(TemplateWith(false, "{not json"), null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        Assert.False(new Ventilation(StandardTemplate(), null, null).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenEmptyAndNotMandatory()
    {
        Assert.True(IsValid(StandardTemplate(mandatory: false), null, " "));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenEmptyAndMandatory()
    {
        Assert.False(IsValid(StandardTemplate(mandatory: true), null, " "));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenEmptyAndMandatoryButDraft()
    {
        Assert.True(IsValid(StandardTemplate(mandatory: true), true, " "));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenEmptyAndMandatoryDeactivated()
    {
        var element = StandardTemplate(mandatory: true);
        element.AbleToDeactivateMandatory = true;
        var filled = new FilledElements { Value = [" "], DeactivateMandatory = true };
        Assert.True(new Ventilation(element, filled, null).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_ForValidSeriesAcrossModes()
    {
        Assert.True(IsValid(StandardTemplate(), null,
            Entry("PCV+", ("af", "14"), ("ie", "1:2"), ("fio2", "40"), ("peep", "8"), ("deltaPinsp", "12"), ("pmax", "35")),
            Entry("ALL", ("fhf", "10"), ("amplitude", "25"), ("map", "12"), ("vt", "2,5"), ("fio2", "60"))));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenEntryHasOnlyAMode()
    {
        Assert.True(IsValid(StandardTemplate(), null, Entry("PCV+")));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenModeDiffersOnlyInCase()
    {
        Assert.True(IsValid(StandardTemplate(), null, Entry("pcv+", ("af", "14"))));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenNullOrEmptyValuesAreSent_EvenForUnassignedParameters()
    {
        // "" and null mean that nothing was entered.
        Assert.True(IsValid(StandardTemplate(), null, Entry("PCV+", ("af", "14"), ("vt", ""), ("map", null))));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenModeIsNotInTemplate()
    {
        Assert.False(IsValid(StandardTemplate(), null, Entry("SIMV", ("af", "14"))));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenParameterIsNotAssignedToMode()
    {
        // The parameter exists, but not in this mode.
        Assert.False(IsValid(StandardTemplate(), null, Entry("PCV+", ("af", "14"), ("vt", "450"))));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenParameterIsUnknown()
    {
        Assert.False(IsValid(StandardTemplate(), null, Entry("ALL", ("trigger", "2"))));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenValueIsANumberInsteadOfAString()
    {
        Assert.False(IsValid(StandardTemplate(), null, $"{{\"timestamp\":\"{Timestamp}\",\"mode\":\"ALL\",\"af\":14}}"));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenTimestampIsMissing()
    {
        Assert.False(IsValid(StandardTemplate(), null, "{\"mode\":\"ALL\",\"af\":\"14\"}"));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenTimestampIsInvalid()
    {
        Assert.False(IsValid(StandardTemplate(), null, "{\"timestamp\":\"gestern\",\"mode\":\"ALL\"}"));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenModeIsMissing()
    {
        Assert.False(IsValid(StandardTemplate(), null, $"{{\"timestamp\":\"{Timestamp}\",\"af\":\"14\"}}"));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("\"BIPAP\"")]
    [InlineData("{not json")]
    public void ValidateFilledElements_ShouldReturnFalse_WhenEntryIsNotAJsonObject(string raw)
    {
        Assert.False(IsValid(StandardTemplate(), null, raw));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenOneOfSeveralEntriesIsInvalid()
    {
        Assert.False(IsValid(StandardTemplate(), null,
            Entry("PCV+", ("af", "14")),
            Entry("PCV+", ("af", "400"))));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenTemplateOptionsAreInvalid()
    {
        var brokenTemplate = TemplateWith(false, Mode("PCV+", "pinsp", "deltaPinsp"));
        Assert.False(IsValid(brokenTemplate, null, Entry("PCV+", ("pinsp", "20"))));
    }

    // "Device" marks real limits from the manuals. They must always be valid.
    [Theory]
    [InlineData("af", "1", true)]
    [InlineData("af", "7,5", true)]      // PB840/980 allows decimals
    [InlineData("af", "150", true)]      // Device: Hamilton C6, Servo-u
    [InlineData("af", "200", true)]
    [InlineData("af", "0", false)]
    [InlineData("af", "201", false)]
    [InlineData("af", "12,55", false)]
    [InlineData("vt", "0,1", true)]      // Very small newborn
    [InlineData("vt", "0,2", true)]      // Device: Babylog VN500
    [InlineData("vt", "0,45", true)]
    [InlineData("vt", "2,5", true)]
    [InlineData("vt", "4000", true)]     // Device: Servo-u
    [InlineData("vt", "0", false)]
    [InlineData("vt", "0,05", false)]
    [InlineData("vt", "0,455", false)]
    [InlineData("vt", "4001", false)]
    [InlineData("ti", "0,1", true)]
    [InlineData("ti", "0,35", true)]
    [InlineData("ti", "12", true)]       // Device: Hamilton C6
    [InlineData("ti", "40", true)]       // Device: Hamilton C6
    [InlineData("ti", "0,05", false)]
    [InlineData("ti", "40,5", false)]
    [InlineData("te", "0,2", true)]      // Device: Hamilton C6
    [InlineData("te", "1,25", true)]
    [InlineData("te", "40", true)]       // Device: Hamilton C6
    [InlineData("te", "0,05", false)]
    [InlineData("te", "40,5", false)]
    [InlineData("ie", "1:2", true)]
    [InlineData("ie", "1:1,5", true)]
    [InlineData("ie", "1:2,0", true)]    // Format of Servo and Hamilton
    [InlineData("ie", "4,00:1", true)]   // Device: PB840/980
    [InlineData("ie", "1:299", true)]    // Device: PB840/980
    [InlineData("ie", "50:1", true)]     // Device: Oxylog 3000 plus
    [InlineData("ie", "0:1", false)]
    [InlineData("ie", "1:0", false)]
    [InlineData("ie", "1-2", false)]
    [InlineData("ie", "1:301", false)]
    [InlineData("ie", "1:2,555", false)]
    [InlineData("fio2", "21", true)]
    [InlineData("fio2", "100", true)]
    [InlineData("fio2", "20", false)]
    [InlineData("fio2", "101", false)]
    [InlineData("fio2", "0,4", false)]   // Not in percent
    [InlineData("peep", "0", true)]
    [InlineData("peep", "5,5", true)]
    [InlineData("peep", "50", true)]     // Device: Servo-u, Evita V500, Hamilton C6
    [InlineData("peep", "60", true)]
    [InlineData("peep", "61", false)]
    [InlineData("peep", "05", false)]
    [InlineData("pinsp", "95", true)]    // Device: Evita V500
    [InlineData("pinsp", "125", true)]   // Device: Servo-u, PB980
    [InlineData("pinsp", "126", false)]
    [InlineData("deltaPinsp", "120", true)] // Device: Servo-u
    [InlineData("deltaPinsp", "126", false)]
    [InlineData("deltaPsupp", "100", true)] // Device: Hamilton C6
    [InlineData("deltaPsupp", "126", false)]
    [InlineData("pmax", "100", true)]    // Device: Evita V500, Hamilton C6
    [InlineData("pmax", "126", false)]
    [InlineData("flow", "0,1", true)]
    [InlineData("flow", "195", true)]    // Device: Hamilton C6
    [InlineData("flow", "200", true)]
    [InlineData("flow", "0", false)]
    [InlineData("flow", "201", false)]
    [InlineData("fhf", "3", true)]       // Device: SLE6000, SensorMedics
    [InlineData("fhf", "10,5", true)]
    [InlineData("fhf", "30", true)]
    [InlineData("fhf", "0", false)]
    [InlineData("fhf", "31", false)]
    [InlineData("amplitude", "180", true)] // Device: SLE6000
    [InlineData("amplitude", "200", true)]
    [InlineData("amplitude", "201", false)]
    [InlineData("map", "55", true)]      // Device: SensorMedics 3100B
    [InlineData("map", "60", true)]
    [InlineData("map", "61", false)]
    public void ValidateFilledElements_EnforcesPlausibilityBounds(string key, string value, bool expected)
    {
        var mode = key == VentilationParameters.DeltaPinsp ? "PCV+" : "ALL";
        Assert.Equal(expected, IsValid(StandardTemplate(), null, Entry(mode, (key, value))));
    }

    [Fact]
    public void EveryCatalogParameter_HasARegexEntry()
    {
        var regexNames = HVO.Domain.Data.Regexes.GetRegexes().Select(r => r.Name).ToHashSet();
        Assert.All(VentilationParameters.All, p => Assert.Contains(p.RegexName, regexNames));
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("ru-RU")]
    public void Compose_RendersWithoutError(string language)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        var field = new Ventilation(StandardTemplate(), new FilledElements
        {
            Value =
            [
                Entry("PCV+", ("af", "14"), ("ie", "1:2"), ("fio2", "40"), ("peep", "8"), ("deltaPinsp", "12"), ("pmax", "35")),
                Entry("ALL", ("fhf", "10"), ("amplitude", "25"), ("map", "12"), ("vt", "2,5"), ("deltaPsupp", "10"))
            ]
        }, null) { Language = language };

        var pdf = Document.Create(doc => doc.Page(page => page.Content().Element(c => field.Compose(c, Colors.Black))))
            .GeneratePdf();

        Assert.NotEmpty(pdf);
    }
}
