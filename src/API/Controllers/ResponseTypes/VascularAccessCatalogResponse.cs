using HVO.Fields;

namespace API.Controllers.ResponseTypes;

// Values of the vascular access field. The app stores them for offline use and translates the labels.
// The version changes with the content.
public sealed record VascularAccessCatalogResponse(
    string Version,
    IReadOnlyList<VascularAccessTypeResponse> Types,
    VascularAccessRegexesResponse Regexes)
{
    public static VascularAccessCatalogResponse Create()
    {
        var types = VascularAccessCatalog.Types
            .Select(t => new VascularAccessTypeResponse(
                t.Key,
                AppTranslationKey.FromResxKey(t.LabelKey),
                t.Deprecated,
                t.SizeUnits.Select(u => new VascularAccessSizeUnitResponse(u.Unit, u.Regex)).ToList(),
                new VascularAccessAttributesResponse(
                    t.Lumens, t.Malfunction, t.Catecholamines, t.Ibp, t.InsertionDepth, t.PositionVerified, t.PortNeedle),
                t.Locations.Select(l => new VascularAccessLocationResponse(
                    l.Key,
                    AppTranslationKey.FromResxKey(l.LabelKey),
                    l.HasSide,
                    l.Deprecated,
                    l.HintKey is null ? null : AppTranslationKey.FromResxKey(l.HintKey))).ToList()))
            .ToList();

        var regexes = new VascularAccessRegexesResponse(
            VascularAccessCatalog.LumensRegex,
            VascularAccessCatalog.FunctioningLumensRegex,
            VascularAccessCatalog.InsertionDepthRegex);

        return new VascularAccessCatalogResponse(CatalogVersion.Compute(new { types, regexes }), types, regexes);
    }
}
