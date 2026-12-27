using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using API.Controllers;
using API.Controllers.ResponseTypes;
using HVO.Domain.Data;
using HVO.Fields;
using Microsoft.AspNetCore.Mvc;

namespace API.Tests.FieldTests;

public class UnitTestBloodGasCatalog
{
    // Other translations that the PDF needs
    private static readonly string[] StaticLabelKeys =
    [
        "BGA_COL_TIME", "BGA_COL_SAMPLE_TYPE", "BGA_COL_OXYGEN_DELIVERY", "BGA_CORRECTED_SHORT", "BGA_LEGEND_CORRECTED"
    ];

    private static IEnumerable<string> CatalogLabelKeys() =>
        BloodGasCatalog.Parameters.Select(p => p.LabelKey)
            .Concat(BloodGasCatalog.Groups.Select(g => g.LabelKey))
            .Concat(BloodGasCatalog.SampleTypes.Select(s => s.LabelKey))
            .Concat(BloodGasCatalog.OxygenDeliveries.Select(o => o.LabelKey));

    [Fact]
    public void Keys_AreUnique()
    {
        static void AssertUnique(IEnumerable<string> keys)
        {
            var list = keys.Select(k => k.ToLowerInvariant()).ToList();
            Assert.Equal(list.Count, list.Distinct().Count());
        }

        AssertUnique(BloodGasCatalog.Parameters.Select(p => p.Key));
        AssertUnique(BloodGasCatalog.Groups.Select(g => g.Key));
        AssertUnique(BloodGasCatalog.SampleTypes.Select(s => s.Key));
        AssertUnique(BloodGasCatalog.OxygenDeliveries.Select(o => o.Key));
        Assert.All(BloodGasCatalog.Parameters, p => AssertUnique(p.Units.Select(u => u.Symbol)));
    }

    [Fact]
    public void NoParameterKey_EndsWithUnit()
    {
        // "<key>Unit" is the unit of a parameter, so no parameter may have such a name.
        Assert.DoesNotContain(BloodGasCatalog.Parameters, p => p.Key.EndsWith("Unit", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void EveryParameter_HasUnits_AndBelongsToAGroup_InGroupOrder()
    {
        Assert.All(BloodGasCatalog.Parameters, p => Assert.NotEmpty(p.Units));

        // The PDF starts a new group whenever the group changes, so the order must match.
        var groupKeys = BloodGasCatalog.Groups.Select(g => g.Key).ToList();
        var order = BloodGasCatalog.Parameters.Select(p => groupKeys.IndexOf(p.Group)).ToList();
        Assert.DoesNotContain(-1, order);
        Assert.Equal(order.OrderBy(i => i), order);
        Assert.All(groupKeys, g => Assert.Contains(BloodGasCatalog.Parameters, p => p.Group == g));
    }

    [Fact]
    public void EveryPattern_IsAnchoredAndCompiles()
    {
        Assert.All(BloodGasCatalog.Parameters.SelectMany(p => p.Units), unit =>
        {
            Assert.StartsWith("^", unit.Pattern);
            Assert.EndsWith("$", unit.Pattern);
            Assert.Equal(unit.Pattern, unit.Matcher.ToString());
            _ = new Regex(unit.Pattern); // The app uses the same pattern
        });
    }

    [Fact]
    public void ContextValues_NeverAcceptComparators_MeasuredValuesAlways()
    {
        // Only measured values can start with "<" or ">".
        foreach (var parameter in BloodGasCatalog.Parameters)
        {
            var isContext = parameter.Group == BloodGasCatalog.ContextGroup;
            Assert.All(parameter.Units, u => Assert.Equal(!isContext, u.Pattern.StartsWith("^[<>]?", StringComparison.Ordinal)));
        }
    }

    [Fact]
    public void RegexEndpointList_DoesNotContainBloodGasPatterns()
    {
        Assert.DoesNotContain(Regexes.GetRegexes(), r => r.Name.StartsWith("Bga", StringComparison.OrdinalIgnoreCase));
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

        var missing = CatalogLabelKeys().Concat(StaticLabelKeys)
            .Where(key => string.IsNullOrWhiteSpace(set!.GetString(key))).ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void CatalogEndpoint_ReturnsFullCatalogWithEmbeddedPatterns()
    {
        var result = new BloodGasController().GetCatalog();

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var catalog = Assert.IsType<BloodGasCatalogResponse>(ok.Value);

        Assert.Matches("^[0-9a-f]{64}$", catalog.Version);
        Assert.Equal(BloodGasCatalog.Parameters.Count, catalog.Parameters.Count);
        Assert.Equal(BloodGasCatalog.SampleTypes.Count, catalog.SampleTypes.Count);
        Assert.Equal(BloodGasCatalog.OxygenDeliveries.Count, catalog.OxygenDeliveries.Count);
        Assert.Equal(BloodGasCatalog.Groups.Count, catalog.Groups.Count);

        var po2 = Assert.Single(catalog.Parameters, p => p.Key == "po2");
        Assert.Equal("acidBase", po2.Group);
        Assert.Equal(new[] { "mmHg", "kPa" }, po2.Units.Select(u => u.Unit)); // The first one is the default
        Assert.All(po2.Units, u => Assert.False(string.IsNullOrEmpty(u.Regex)));
        Assert.Equal("bloodGasParameterPo2", po2.LabelKey);

        Assert.Contains(catalog.SampleTypes, s => s.Key == "ecmoPostOxygenator" && s.LabelKey == "bloodGasSampleEcmoPostOxygenator");
        Assert.Contains(catalog.OxygenDeliveries, o => o.Key == "nasalCannula" && o.LabelKey == "bloodGasO2NasalCannula");
    }

    [Fact]
    public void AllAppTranslationKeys_AreValidIdentifiers_AndUnique()
    {
        var appKeys = CatalogLabelKeys().Concat(StaticLabelKeys).Select(AppTranslationKey.FromResxKey).ToList();

        Assert.All(appKeys, key => Assert.Matches("^bloodGas[A-Za-z0-9]*$", key));
        Assert.Equal(appKeys.Count, appKeys.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void CatalogVersion_IsStable_ForUnchangedCatalog()
    {
        Assert.Equal(BloodGasCatalogResponse.Create().Version, BloodGasCatalogResponse.Create().Version);
    }
}
