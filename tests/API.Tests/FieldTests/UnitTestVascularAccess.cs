using System.Text.Json;
using HVO.Domain;
using HVO.Fields;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace API.Tests.FieldTests;

public class UnitTestVascularAccess
{
    private static string AccessTypeOption(string name) =>
        JsonSerializer.Serialize(new { Type = "AccessType", Name = name });

    private static Element TemplateWith(bool mandatory = false, List<string>? options = null) =>
        new() { Name = "Gefäßzugänge", Mandatory = mandatory, Options = options };

    private static string Entry(params (string Key, object? Value)[] values) =>
        JsonSerializer.Serialize(values.ToDictionary(v => v.Key, v => v.Value));

    private static bool IsValid(Element element, bool? draft = null, params string?[] values) =>
        new VascularAccess(element, new FilledElements { Value = values.ToList() }, draft).ValidateFilledElements();

    private static bool IsValidEntry(params (string Key, object? Value)[] values) =>
        IsValid(TemplateWith(), null, Entry(values));

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WithoutOptions()
    {
        Assert.True(new VascularAccess(TemplateWith(options: null), null, null).ValidateTemplate());
        Assert.True(new VascularAccess(TemplateWith(options: []), null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_ForRestrictedTypes()
    {
        var element = TemplateWith(options: [AccessTypeOption("pvc"), AccessTypeOption("IO")]);
        Assert.True(new VascularAccess(element, null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenNameIsEmpty()
    {
        var element = TemplateWith();
        element.Name = " ";
        Assert.False(new VascularAccess(element, null, null).ValidateTemplate());
    }

    [Theory]
    [InlineData("{\"Type\":\"AccessType\",\"Name\":\"ecmo\"}")] // Unknown type
    [InlineData("{\"Type\":\"Mode\",\"Name\":\"pvc\"}")]        // Wrong option type
    [InlineData("{not json")]
    public void ValidateTemplate_ShouldReturnFalse_ForInvalidOption(string option)
    {
        Assert.False(new VascularAccess(TemplateWith(options: [option]), null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenTypeIsListedTwice()
    {
        var element = TemplateWith(options: [AccessTypeOption("pvc"), AccessTypeOption("PVC")]);
        Assert.False(new VascularAccess(element, null, null).ValidateTemplate());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        Assert.False(new VascularAccess(TemplateWith(), null, null).ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_HandlesEmptyValueLikeOtherFields()
    {
        Assert.True(IsValid(TemplateWith(mandatory: false), null, " "));
        Assert.False(IsValid(TemplateWith(mandatory: true), null, " "));
        Assert.True(IsValid(TemplateWith(mandatory: true), true, " "));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_ForMinimalEntry()
    {
        Assert.True(IsValidEntry(("type", "pvc"), ("location", "forearm")));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_ForFullCvcEntry()
    {
        Assert.True(IsValidEntry(
            ("type", "cvc"), ("location", "internalJugularVein"), ("side", "right"),
            ("size", "8,5"), ("sizeUnit", "Fr"), ("lumens", "3"), ("functioningLumens", "2"),
            ("insertionDepth", "15"), ("placedAt", "2026-09-27T14:30:00"),
            ("catecholamines", true), ("positionVerified", true), ("limitedAsepsis", true), ("removed", true)));
    }

    [Theory]
    [InlineData(null, "forearm")]              // No type
    [InlineData("pvc", null)]                  // No location
    [InlineData("ecmo", "femoralVein")]        // Unknown type
    [InlineData("pvc", "internalJugularVein")] // Wrong location for this type
    [InlineData("arterial", "femoralVein")]    // A vein for an arterial access
    public void ValidateFilledElements_ShouldReturnFalse_ForInvalidTypeOrLocation(string? type, string? location)
    {
        Assert.False(IsValidEntry(("type", type), ("location", location)));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenTypeIsNotOfferedByTemplate()
    {
        var element = TemplateWith(options: [AccessTypeOption("pvc")]);
        Assert.False(IsValid(element, null, Entry(("type", "io"), ("location", "proximalTibia"))));
    }

    [Theory]
    [InlineData("pvc", "forearm", "LEFT", true)]
    [InlineData("pvc", "forearm", "middle", false)]
    [InlineData("uvc", "umbilicus", "left", false)] // Has no side
    [InlineData("io", "sternum", "right", false)]   // Has no side
    [InlineData("io", "sternum", null, true)]
    public void ValidateFilledElements_ValidatesSide(string type, string location, string? side, bool expected)
    {
        Assert.Equal(expected, IsValidEntry(("type", type), ("location", location), ("side", side)));
    }

    [Theory]
    [InlineData("pvc", "forearm", "18", null, true)]            // Only one unit, so it is optional
    [InlineData("pvc", "forearm", "18", "G", true)]
    [InlineData("pvc", "forearm", "18", "mm", false)]           // Wrong unit
    [InlineData("arterial", "radialArtery", "20", null, false)] // Two units, so one must be selected
    [InlineData("arterial", "radialArtery", "20", "G", true)]
    [InlineData("arterial", "femoralArtery", "4", "Fr", true)]  // PiCCO catheter
    [InlineData("picc", "basilicVein", "1", "Fr", true)]        // PICC for newborns
    [InlineData("picc", "basilicVein", "28", "G", true)]        // The same PICC in gauge
    [InlineData("io", "proximalTibia", "25", null, true)]       // Length of an EZ-IO needle
    [InlineData("port", "chestWall", "20", null, true)]         // Huber needle
    [InlineData("uvc", "umbilicus", "3,5", null, true)]
    public void ValidateFilledElements_ValidatesSizeAndUnit(string type, string location, string size, string? unit, bool expected)
    {
        Assert.Equal(expected, IsValidEntry(("type", type), ("location", location), ("size", size), ("sizeUnit", unit)));
    }

    [Theory]
    [InlineData("10", true)]
    [InlineData("26", true)]
    [InlineData("30", true)]
    [InlineData("9", false)]
    [InlineData("31", false)]
    [InlineData("18,5", false)]
    public void ValidateFilledElements_GaugeBounds(string size, bool expected)
    {
        Assert.Equal(expected, IsValidEntry(("type", "pvc"), ("location", "forearm"), ("size", size)));
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("8,5", true)]
    [InlineData("23", true)] // Impella 5.5
    [InlineData("30", true)]
    [InlineData("0", false)]
    [InlineData("30,5", false)]
    [InlineData("8,55", false)]
    public void ValidateFilledElements_FrenchBounds(string size, bool expected)
    {
        Assert.Equal(expected, IsValidEntry(("type", "arterialSheath"), ("location", "axillaryArtery"), ("size", size)));
    }

    [Theory]
    [InlineData("5", true)]
    [InlineData("15", true)]
    [InlineData("45", true)]
    [InlineData("60", true)]
    [InlineData("4", false)]
    [InlineData("61", false)]
    public void ValidateFilledElements_NeedleLengthBounds(string size, bool expected)
    {
        Assert.Equal(expected, IsValidEntry(("type", "io"), ("location", "proximalHumerus"), ("size", size)));
    }

    [Theory]
    [InlineData("pvc", "forearm", "1", null, false)] // A PVC has no lumens
    [InlineData("cvc", "femoralVein", "5", null, true)]
    [InlineData("cvc", "femoralVein", "9", null, true)]
    [InlineData("cvc", "femoralVein", "0", null, false)]
    [InlineData("cvc", "femoralVein", "10", null, false)]
    [InlineData("cvc", "femoralVein", "3", "3", true)]
    [InlineData("cvc", "femoralVein", "3", "0", true)]
    [InlineData("cvc", "femoralVein", "3", "4", false)] // More working lumens than lumens
    [InlineData("cvc", "femoralVein", null, "2", false)] // The total number is missing
    public void ValidateFilledElements_ValidatesLumens(string type, string location, string? lumens, string? functioning, bool expected)
    {
        Assert.Equal(expected, IsValidEntry(
            ("type", type), ("location", location), ("lumens", lumens), ("functioningLumens", functioning)));
    }

    [Theory]
    [InlineData("cvc", "15", true)]
    [InlineData("cvc", "0,5", true)]
    [InlineData("cvc", "80", true)]
    [InlineData("cvc", "0,4", false)]
    [InlineData("cvc", "80,5", false)]
    [InlineData("pvc", "5", false)] // Not possible for a PVC
    public void ValidateFilledElements_ValidatesInsertionDepth(string type, string depth, bool expected)
    {
        var location = type == "pvc" ? "forearm" : "subclavianVein";
        Assert.Equal(expected, IsValidEntry(("type", type), ("location", location), ("insertionDepth", depth)));
    }

    [Theory]
    [InlineData("arterial", "radialArtery", "catecholamines", false)] // Never into an artery
    [InlineData("arterialSheath", "femoralArtery", "catecholamines", false)]
    [InlineData("uac", "umbilicus", "catecholamines", false)]
    [InlineData("pvc", "forearm", "catecholamines", true)]            // Allowed (AWMF 2025)
    [InlineData("io", "proximalTibia", "catecholamines", true)]
    [InlineData("pvc", "forearm", "ibp", false)]
    [InlineData("arterial", "radialArtery", "ibp", true)]
    [InlineData("uac", "umbilicus", "ibp", true)]
    [InlineData("cvc", "femoralVein", "portNeedle", false)]
    [InlineData("port", "chestWall", "portNeedle", true)]
    [InlineData("pvc", "forearm", "positionVerified", false)]
    [InlineData("cvc", "femoralVein", "positionVerified", true)]
    [InlineData("cvc", "femoralVein", "malfunction", false)]          // Uses functioningLumens instead
    [InlineData("pvc", "forearm", "malfunction", true)]
    [InlineData("port", "upperArm", "removed", true)]                 // Possible for every type
    [InlineData("uvc", "umbilicus", "limitedAsepsis", true)]
    public void ValidateFilledElements_EnforcesFlagMatrix(string type, string location, string flag, bool expected)
    {
        Assert.Equal(expected, IsValidEntry(("type", type), ("location", location), (flag, true)));
    }

    [Fact]
    public void ValidateFilledElements_AcceptsFalseForNonApplicableFlags()
    {
        // "false" is allowed, because the app also sends empty checkboxes.
        Assert.True(IsValidEntry(("type", "arterial"), ("location", "radialArtery"), ("catecholamines", false)));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFlagIsAString()
    {
        Assert.False(IsValidEntry(("type", "pvc"), ("location", "forearm"), ("catecholamines", "true")));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenNumberIsNotAString()
    {
        Assert.False(IsValidEntry(("type", "cvc"), ("location", "femoralVein"), ("lumens", 3)));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_ForUnknownKey()
    {
        Assert.False(IsValidEntry(("type", "pvc"), ("location", "forearm"), ("color", "green")));
    }

    [Theory]
    [InlineData("2026-09-27T14:30:00", true)]
    [InlineData("gestern", false)]
    public void ValidateFilledElements_ValidatesPlacedAt(string placedAt, bool expected)
    {
        Assert.Equal(expected, IsValidEntry(("type", "io"), ("location", "proximalTibia"), ("placedAt", placedAt)));
    }

    [Fact]
    public void ValidateFilledElements_IgnoresNullAndEmptyValues()
    {
        Assert.True(IsValidEntry(("type", "pvc"), ("location", "forearm"), ("size", ""), ("lumens", null), ("ibp", null)));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("\"pvc\"")]
    [InlineData("{not json")]
    public void ValidateFilledElements_ShouldReturnFalse_WhenEntryIsNotAJsonObject(string raw)
    {
        Assert.False(IsValid(TemplateWith(), null, raw));
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenOneOfSeveralEntriesIsInvalid()
    {
        Assert.False(IsValid(TemplateWith(), null,
            Entry(("type", "pvc"), ("location", "forearm")),
            Entry(("type", "arterial"), ("location", "radialArtery"), ("catecholamines", true))));
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("ru-RU")]
    public void Compose_RendersWithoutError(string language)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        var field = new VascularAccess(TemplateWith(), new FilledElements
        {
            Value =
            [
                Entry(("type", "cvc"), ("location", "internalJugularVein"), ("side", "right"), ("size", "8,5"),
                    ("sizeUnit", "Fr"), ("lumens", "3"), ("functioningLumens", "2"), ("insertionDepth", "15"),
                    ("catecholamines", true), ("positionVerified", true), ("placedAt", "2026-09-27T07:30:00")),
                Entry(("type", "pvc"), ("location", "forearm"), ("side", "left"), ("size", "18"), ("removed", true)),
                Entry(("type", "uvc"), ("location", "umbilicus")),
                Entry(("type", "io"), ("location", "sternum"), ("limitedAsepsis", true))
            ]
        }, null) { Language = language };

        var pdf = Document.Create(doc => doc.Page(page => page.Content().Element(c => field.Compose(c, Colors.Black))))
            .GeneratePdf();

        Assert.NotEmpty(pdf);
    }
}
