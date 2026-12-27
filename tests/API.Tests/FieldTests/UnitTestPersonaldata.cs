using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestPersonaldata
{
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenOptionsAreValid()
    {
        var element = new Element { Options = new List<string> { "{\"Name\":\"Vorname\",\"Type\":\"Firstname\"}", "{\"Name\":\"Nachname\",\"Type\":\"Lastname\"}", "{\"Name\":\"Geburtstag\",\"Type\":\"Birthday\"}", "{\"Name\":\"Geschlecht\",\"Type\":\"Gender\"}" } };
        var personaldataField = new Personaldata(element, null, false);

        var result = personaldataField.ValidateTemplate();

        Assert.True(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenOptionsAreValidButNotAll()
    {
        var element = new Element { Options = new List<string> { "{\"Name\":\"Vorname\",\"Type\":\"Firstname\"}", "{\"Name\":\"Nachname\",\"Type\":\"Lastname\"}", "{\"Name\":\"Geburtstag\",\"Type\":\"Birthday\"}" } };
        var personaldataField = new Personaldata(element, null, false);

        var result = personaldataField.ValidateTemplate();

        Assert.True(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenOptionsAreInvalid()
    {
        var element = new Element { Options = new List<string> { "InvalidOption" } };
        var personaldataField = new Personaldata(element, null, false);

        var result = personaldataField.ValidateTemplate();

        Assert.False(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsValid()
    {
        var element = new Element { Options = new List<string> { "{\"Name\":\"Vorname\",\"Type\":\"Firstname\"}", "{\"Name\":\"Nachname\",\"Type\":\"Lastname\"}", "{\"Name\":\"Geburtstag\",\"Type\":\"Birthday\"}", "{\"Name\":\"Geschlecht\",\"Type\":\"Gender\"}" } };
        var filledElement = new FilledElements { Value = new List<string> { "{\"Type\":\"Firstname\",\"Value\":\"Max\"}", "{\"Type\":\"Lastname\",\"Value\":\"Mustermann\"}", "{\"Type\":\"Birthday\",\"Value\":\"01.01.1990\"}", "{\"Type\":\"Gender\",\"Value\":\"M\"}" } };
        var personaldataField = new Personaldata(element, filledElement, false);

        var result = personaldataField.ValidateFilledElements();

        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsNull()
    {
        var element = new Element { Options = new List<string> { "{\"Name\":\"Vorname\",\"Type\":\"Firstname\"}", "{\"Name\":\"Nachname\",\"Type\":\"Lastname\"}", "{\"Name\":\"Geburtstag\",\"Type\":\"Birthday\"}", "{\"Name\":\"Geschlecht\",\"Type\":\"Gender\"}" } };
        var filledElement = new FilledElements { Value = new List<string> { "{\"Type\":\"Firstname\",\"Value\":\"\"}", "{\"Type\":\"Lastname\",\"Value\":\"\"}", "{\"Type\":\"Birthday\",\"Value\":\"\"}", "{\"Type\":\"Gender\",\"Value\":\"\"}" } };
        var personaldataField = new Personaldata(element, filledElement, false);

        var result = personaldataField.ValidateFilledElements();

        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNullAndMandatory()
    {
        var element = new Element { Mandatory = true, Options = new List<string> { "{\"Name\":\"Vorname\",\"Type\":\"Firstname\"}", "{\"Name\":\"Nachname\",\"Type\":\"Lastname\"}", "{\"Name\":\"Geburtstag\",\"Type\":\"Birthday\"}", "{\"Name\":\"Geschlecht\",\"Type\":\"Gender\"}" } };
        var filledElement = new FilledElements { Value = new List<string> { "{\"Type\":\"Firstname\",\"Value\":\"\"}", "{\"Type\":\"Lastname\",\"Value\":\"\"}", "{\"Type\":\"Birthday\",\"Value\":\"\"}", "{\"Type\":\"Gender\",\"Value\":\"\"}" } };
        var personaldataField = new Personaldata(element, filledElement, false);

        var result = personaldataField.ValidateFilledElements();

        Assert.False(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsNullAndMandatoryAndDraft()
    {
        var element = new Element { Mandatory = true, Options = new List<string> { "{\"Name\":\"Vorname\",\"Type\":\"Firstname\"}", "{\"Name\":\"Nachname\",\"Type\":\"Lastname\"}", "{\"Name\":\"Geburtstag\",\"Type\":\"Birthday\"}", "{\"Name\":\"Geschlecht\",\"Type\":\"Gender\"}" } };
        var filledElement = new FilledElements { Value = new List<string> { "{\"Type\":\"Firstname\",\"Value\":\"\"}", "{\"Type\":\"Lastname\",\"Value\":\"\"}", "{\"Type\":\"Birthday\",\"Value\":\"\"}", "{\"Type\":\"Gender\",\"Value\":\"\"}" } };
        var personaldataField = new Personaldata(element, filledElement, true);

        var result = personaldataField.ValidateFilledElements();

        Assert.True(result);
    }

    private static readonly string[] AllTypes =
        ["Firstname", "Lastname", "Birthday", "Gender", "Street", "HouseNumber", "ZipCode", "City", "InsuranceName", "InsuranceIk", "InsuranceNumber"];

    private static Element Template(bool mandatory, params string[] types) => new()
    {
        Mandatory = mandatory,
        Options = types.Select(type => $"{{\"Name\":\"{type}\",\"Type\":\"{type}\"}}").ToList()
    };

    // In the order of the template. All other types stay empty.
    private static FilledElements Values(Element template, params (string Type, string Value)[] filled) => new()
    {
        Value = template.Options!
            .Select(option => System.Text.Json.JsonSerializer.Deserialize<OptionClass>(option)!.Type)
            .Select(type => $"{{\"Type\":\"{type}\",\"Value\":\"{filled.FirstOrDefault(f => f.Type == type).Value}\"}}")
            .ToList<string?>()
    };

    private static bool IsValid(Element template, params (string Type, string Value)[] filled) =>
        new Personaldata(template, Values(template, filled), false).ValidateFilledElements();

    [Fact]
    public void ValidateTemplate_AcceptsInsuranceOptions()
    {
        Assert.True(new Personaldata(Template(true, AllTypes), null, false).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_RejectsInsuranceDetailsWithoutInsuranceName()
    {
        var element = Template(true, "Firstname", "Lastname", "InsuranceIk", "InsuranceNumber");
        Assert.False(new Personaldata(element, null, false).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_RejectsUnknownAndDuplicateTypes()
    {
        Assert.False(new Personaldata(Template(false, "Firstname", "CardNumber"), null, false).ValidateTemplate());
        Assert.False(new Personaldata(Template(false, "Firstname", "Firstname"), null, false).ValidateTemplate());
    }

    [Fact]
    public void Mandatory_RequiresFirstAndLastname_BirthdayAndGenderOptional()
    {
        var element = Template(true, "Firstname", "Lastname", "Birthday", "Gender");

        Assert.True(IsValid(element, ("Firstname", "Max"), ("Lastname", "Mustermann")));
        Assert.False(IsValid(element, ("Lastname", "Mustermann"), ("Birthday", "1990-05-23"), ("Gender", "M")));
    }

    [Fact]
    public void Mandatory_WithInsurance_RequiresInsuranceNameOnly()
    {
        var element = Template(true, AllTypes);

        Assert.True(IsValid(element, ("Firstname", "Max"), ("Lastname", "Mustermann"), ("InsuranceName", "AOK BY")));
        Assert.False(IsValid(element, ("Firstname", "Max"), ("Lastname", "Mustermann"),
            ("InsuranceIk", "108310400"), ("InsuranceNumber", "A123456780")));
    }

    [Fact]
    public void NotMandatory_InsuranceFieldsOptional()
    {
        var element = Template(false, AllTypes);

        Assert.True(IsValid(element, ("Birthday", "1990-05-23")));
        Assert.True(new Personaldata(element, Values(element), false).ValidateFilledElements());
    }

    [Fact]
    public void Address_IsOptionalInTemplateAndValues()
    {
        var withAddress = Template(true, "Firstname", "Lastname", "Street", "HouseNumber", "ZipCode", "City", "InsuranceName");
        Assert.True(new Personaldata(withAddress, null, false).ValidateTemplate());
        Assert.True(new Personaldata(Template(false, "Street", "HouseNumber", "ZipCode", "City"), null, false).ValidateTemplate());

        Assert.True(IsValid(withAddress, ("Firstname", "Max"), ("Lastname", "Mustermann"), ("InsuranceName", "AOK BY")));
        Assert.True(IsValid(withAddress, ("Firstname", "Max"), ("Lastname", "Mustermann"), ("InsuranceName", "AOK BY"),
            ("Street", "Hauptstr."), ("HouseNumber", "1a"), ("ZipCode", "73430"), ("City", "Aalen")));
        Assert.False(IsValid(withAddress, ("Street", "Hauptstr."), ("HouseNumber", "1a"), ("ZipCode", "73430"), ("City", "Aalen")));
    }

    [Fact]
    public void Mandatory_DeactivatedOrDraft_NothingRequired()
    {
        var element = Template(true, AllTypes);
        element.AbleToDeactivateMandatory = true;
        var deactivated = Values(element, ("Birthday", "1990-05-23"));
        deactivated.DeactivateMandatory = true;

        Assert.True(new Personaldata(element, deactivated, false).ValidateFilledElements());
        Assert.True(new Personaldata(element, Values(element, ("Gender", "W")), true).ValidateFilledElements());
    }

    [Fact]
    public void Mandatory_TemplateWithoutNameOptions_RequiresAnyValue()
    {
        var element = Template(true, "Birthday", "Gender");

        Assert.True(IsValid(element, ("Gender", "W")));
        Assert.False(IsValid(element));
    }

    [Theory]
    [InlineData("Gender", "M", true)]
    [InlineData("Gender", "W", true)]
    [InlineData("Gender", "D", false)]
    [InlineData("Gender", "U", false)]
    [InlineData("Gender", "Männlich", false)]
    [InlineData("InsuranceIk", "108310400", true)]
    [InlineData("InsuranceIk", "10831040", false)]
    [InlineData("InsuranceIk", "1083104000", false)]
    [InlineData("InsuranceIk", "10831040O", false)]
    [InlineData("InsuranceNumber", "A123456780", true)]
    [InlineData("InsuranceNumber", "a123456780", false)]
    [InlineData("InsuranceNumber", "1234567890", false)]
    [InlineData("InsuranceNumber", "A12345678", false)]
    [InlineData("InsuranceName", "irgendein Kürzel", true)]
    public void FilledValues_AreCheckedAgainstRegex(string type, string value, bool expected)
    {
        var element = Template(false, AllTypes);
        Assert.Equal(expected, IsValid(element, (type, value)));
    }

    [Fact]
    public void RegexEndpoint_DeliversPersonaldataRegexes()
    {
        var names = HVO.Domain.Data.Regexes.GetRegexes().Select(r => r.Name).ToList();
        Assert.Contains("Gender", names);
        Assert.Contains("InsuranceIk", names);
        Assert.Contains("InsuranceNumber", names);
    }

    private static readonly string[] AllTypesWithSelfPayer = [..AllTypes, "SelfPayer"];

    [Fact]
    public void ValidateTemplate_SelfPayerRequiresInsuranceName()
    {
        Assert.True(new Personaldata(Template(false, AllTypesWithSelfPayer), null, false).ValidateTemplate());
        Assert.False(new Personaldata(Template(false, "Firstname", "Lastname", "SelfPayer"), null, false)
            .ValidateTemplate());
    }

    [Fact]
    public void Mandatory_SelfPayer_InsuranceNameNotRequired()
    {
        var element = Template(true, AllTypesWithSelfPayer);

        Assert.True(IsValid(element, ("Firstname", "Max"), ("Lastname", "Mustermann"), ("SelfPayer", "true")));
        Assert.False(IsValid(element, ("Firstname", "Max"), ("Lastname", "Mustermann"), ("SelfPayer", "false")));
        Assert.False(IsValid(element, ("Firstname", "Max"), ("Lastname", "Mustermann")));
        Assert.True(IsValid(element, ("Firstname", "Max"), ("Lastname", "Mustermann"), ("SelfPayer", "false"),
            ("InsuranceName", "AOK BY")));
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", true)]
    [InlineData("ja", false)]
    [InlineData("1", false)]
    public void SelfPayer_MustBeBoolean(string value, bool expected)
    {
        var element = Template(false, AllTypesWithSelfPayer);
        Assert.Equal(expected, IsValid(element, ("SelfPayer", value)));
    }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public void Compose_RendersSelfPayer(string selfPayer)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var element = Template(true, AllTypesWithSelfPayer);
        var field = new Personaldata(element, Values(element, ("Firstname", "Max"), ("Lastname", "Mustermann"),
            ("SelfPayer", selfPayer), ("InsuranceName", "AOK BY")), false) { Language = "de-DE" };

        var pdf = Document.Create(doc => doc.Page(page => page.Content().Element(c => field.Compose(c, Colors.Black))))
            .GeneratePdf();

        Assert.NotEmpty(pdf);
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("uk-UA")]
    public void Compose_RendersInsuranceData(string language)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var element = Template(true, AllTypes);
        var field = new Personaldata(element, Values(element, ("Firstname", "Max"), ("Lastname", "Mustermann"),
            ("Birthday", "1990-05-23"), ("Gender", "W"), ("Street", "Hauptstr."), ("HouseNumber", "1a"), ("ZipCode", "73430"),
            ("City", "Aalen"), ("InsuranceName", "AOK BY"),
            ("InsuranceIk", "108310400"), ("InsuranceNumber", "A123456780")), false) { Language = language };

        var pdf = Document.Create(doc => doc.Page(page => page.Content().Element(c => field.Compose(c, Colors.Black))))
            .GeneratePdf();

        Assert.NotEmpty(pdf);
    }
}
