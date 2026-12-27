using System.Globalization;
using System.Resources;
using API.Controllers;
using API.Controllers.ResponseTypes;
using HVO.Domain.Data;
using HVO.Fields;
using Microsoft.AspNetCore.Mvc;

namespace API.Tests.FieldTests;

public class UnitTestVascularAccessCatalog
{
    // Other translations that the PDF needs
    private static readonly string[] StaticLabelKeys =
    [
        "VASC_SIDE_LEFT", "VASC_SIDE_RIGHT",
        "VASC_COL_TYPE", "VASC_COL_LOCATION", "VASC_COL_SIZE", "VASC_COL_LUMENS", "VASC_COL_DEPTH",
        "VASC_COL_PLACED", "VASC_COL_NOTES", "VASC_FUNCTIONING",
        "VASC_NOTE_CATECHOLAMINES", "VASC_NOTE_IBP", "VASC_NOTE_PORT_NEEDLE", "VASC_NOTE_POSITION_VERIFIED",
        "VASC_NOTE_LIMITED_ASEPSIS", "VASC_NOTE_MALFUNCTION", "VASC_NOTE_REMOVED"
    ];

    private static IEnumerable<string> AllLabelKeys() =>
        VascularAccessCatalog.Types.Select(t => t.LabelKey)
            .Concat(VascularAccessCatalog.Types.SelectMany(t => t.Locations).Select(l => l.LabelKey))
            .Concat(VascularAccessCatalog.Types.SelectMany(t => t.Locations).Select(l => l.HintKey).OfType<string>())
            .Concat(StaticLabelKeys)
            .Distinct();

    [Fact]
    public void TypeKeys_AreUnique_AndEveryTypeHasLocations()
    {
        var keys = VascularAccessCatalog.Types.Select(t => t.Key.ToLowerInvariant()).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.All(VascularAccessCatalog.Types, t => Assert.NotEmpty(t.Locations));
    }

    [Fact]
    public void LocationKeys_AreUniquePerType_AndMapToOneLabel()
    {
        foreach (var type in VascularAccessCatalog.Types)
        {
            var keys = type.Locations.Select(l => l.Key.ToLowerInvariant()).ToList();
            Assert.Equal(keys.Count, keys.Distinct().Count());
        }

        // A location means the same for every type.
        var labelsPerKey = VascularAccessCatalog.Types.SelectMany(t => t.Locations)
            .GroupBy(l => l.Key)
            .Where(g => g.Select(l => (l.LabelKey, l.HasSide)).Distinct().Count() > 1);
        Assert.Empty(labelsPerKey);
    }

    [Fact]
    public void ArterialTypes_NeverAllowCatecholamines()
    {
        Assert.All(VascularAccessCatalog.Types.Where(t => t.Ibp), t => Assert.False(t.Catecholamines));
    }

    [Fact]
    public void RegexEndpointList_DoesNotContainVascularAccessPatterns()
    {
        // The app gets this field only from the catalog, not from the regex endpoint.
        Assert.DoesNotContain(Regexes.GetRegexes(), r => r.Name.StartsWith("Vasc", StringComparison.Ordinal));
    }

    [Fact]
    public void EveryPattern_IsAnchoredAndCompiles()
    {
        var patterns = VascularAccessCatalog.Types.SelectMany(t => t.SizeUnits).Select(u => u.Regex)
            .Append(VascularAccessCatalog.LumensRegex)
            .Append(VascularAccessCatalog.FunctioningLumensRegex)
            .Append(VascularAccessCatalog.InsertionDepthRegex);

        Assert.All(patterns, pattern =>
        {
            Assert.StartsWith("^", pattern);
            Assert.EndsWith("$", pattern);
            _ = new System.Text.RegularExpressions.Regex(pattern);
        });
    }

    [Theory]
    [InlineData("")] // English
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("ru")]
    [InlineData("uk")]
    public void EveryLabelKey_IsTranslated(string culture)
    {
        var resources = new ResourceManager("HVO.Fields.Fields", typeof(HVO.Fields.Fields).Assembly);
        var set = resources.GetResourceSet(CultureInfo.GetCultureInfo(culture), createIfNotExists: true, tryParents: false);
        Assert.NotNull(set);

        var missing = AllLabelKeys().Where(key => string.IsNullOrWhiteSpace(set!.GetString(key))).ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void CatalogEndpoint_ReturnsFullCatalogWithEmbeddedPatterns()
    {
        var result = new VascularAccessController().GetCatalog();

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var catalog = Assert.IsType<VascularAccessCatalogResponse>(ok.Value);

        Assert.Equal(VascularAccessCatalog.Types.Count, catalog.Types.Count);
        Assert.Matches("^[0-9a-f]{64}$", catalog.Version);

        Assert.Equal(VascularAccessCatalog.LumensRegex, catalog.Regexes.Lumens);
        Assert.Equal(VascularAccessCatalog.FunctioningLumensRegex, catalog.Regexes.FunctioningLumens);
        Assert.Equal(VascularAccessCatalog.InsertionDepthRegex, catalog.Regexes.InsertionDepth);

        var arterial = Assert.Single(catalog.Types, t => t.Key == "arterial");
        Assert.False(arterial.Attributes.Catecholamines);
        Assert.Equal(new[] { "G", "Fr" }, arterial.SizeUnits.Select(u => u.Unit));
        Assert.All(arterial.SizeUnits, u => Assert.False(string.IsNullOrEmpty(u.Regex)));

        var io = Assert.Single(catalog.Types, t => t.Key == "io");
        var sternum = Assert.Single(io.Locations, l => l.Key == "sternum");
        Assert.False(sternum.HasSide);
        Assert.Equal("vascularAccessHintAdultsOnly", sternum.HintKey);
    }

    [Theory]
    [InlineData("VASC_TYPE_PVC", "vascularAccessTypePvc")]
    [InlineData("VASC_TYPE_ARTERIAL_SHEATH", "vascularAccessTypeArterialSheath")]
    [InlineData("VASC_LOC_RADIAL_ARTERY", "vascularAccessLocationRadialArtery")]
    [InlineData("VASC_LOC_POSTERIOR_TIBIAL_ARTERY", "vascularAccessLocationPosteriorTibialArtery")]
    [InlineData("VASC_COL_SIZE", "vascularAccessColumnSize")]
    [InlineData("VASC_NOTE_IBP", "vascularAccessNoteIbp")]
    [InlineData("VASC_HINT_ADULTS_ONLY", "vascularAccessHintAdultsOnly")]
    [InlineData("VASC_FUNCTIONING", "vascularAccessFunctioning")]
    public void AppTranslationKey_ConvertsToLowerCamelCase(string resxKey, string expected)
    {
        Assert.Equal(expected, AppTranslationKey.FromResxKey(resxKey));
    }

    [Fact]
    public void AllAppTranslationKeys_AreValidIdentifiers_AndUnique()
    {
        var appKeys = AllLabelKeys().Select(AppTranslationKey.FromResxKey).ToList();

        Assert.All(appKeys, key => Assert.Matches("^[a-z][A-Za-z0-9]*$", key));
        Assert.Equal(appKeys.Count, appKeys.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void CatalogEndpoint_DeliversOnlyAppTranslationKeys()
    {
        var catalog = VascularAccessCatalogResponse.Create();
        var delivered = catalog.Types.Select(t => t.LabelKey)
            .Concat(catalog.Types.SelectMany(t => t.Locations).Select(l => l.LabelKey))
            .Concat(catalog.Types.SelectMany(t => t.Locations).Select(l => l.HintKey).OfType<string>());

        Assert.All(delivered, key => Assert.StartsWith("vascularAccess", key, StringComparison.Ordinal));
    }

    [Fact]
    public void CatalogVersion_IsStable_ForUnchangedCatalog()
    {
        Assert.Equal(VascularAccessCatalogResponse.Create().Version, VascularAccessCatalogResponse.Create().Version);
    }
}
