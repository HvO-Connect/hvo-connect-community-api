using HVO.Fields;

namespace API.Controllers.ResponseTypes;

// Values and units of the blood gas field. The app stores them for offline use and translates the labels.
// The version changes with the content.
public sealed record BloodGasCatalogResponse(
    string Version,
    IReadOnlyList<BloodGasOptionResponse> Groups,
    IReadOnlyList<BloodGasParameterResponse> Parameters,
    IReadOnlyList<BloodGasOptionResponse> SampleTypes,
    IReadOnlyList<BloodGasOptionResponse> OxygenDeliveries)
{
    public static BloodGasCatalogResponse Create()
    {
        var groups = ToResponses(BloodGasCatalog.Groups);
        var parameters = BloodGasCatalog.Parameters
            .Select(p => new BloodGasParameterResponse(
                p.Key,
                AppTranslationKey.FromResxKey(p.LabelKey),
                p.Group,
                p.Deprecated,
                p.Units.Select(u => new BloodGasUnitResponse(u.Symbol, u.Pattern)).ToList()))
            .ToList();
        var sampleTypes = ToResponses(BloodGasCatalog.SampleTypes);
        var oxygenDeliveries = ToResponses(BloodGasCatalog.OxygenDeliveries);

        var version = CatalogVersion.Compute(new { groups, parameters, sampleTypes, oxygenDeliveries });
        return new BloodGasCatalogResponse(version, groups, parameters, sampleTypes, oxygenDeliveries);
    }

    private static List<BloodGasOptionResponse> ToResponses(IEnumerable<BloodGasCatalog.Option> options) =>
        options.Select(o => new BloodGasOptionResponse(o.Key, AppTranslationKey.FromResxKey(o.LabelKey), o.Deprecated)).ToList();
}
