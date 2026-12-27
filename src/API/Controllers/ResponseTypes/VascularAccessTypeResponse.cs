namespace API.Controllers.ResponseTypes;

public sealed record VascularAccessTypeResponse(
    string Key,
    string LabelKey,
    bool Deprecated,
    IReadOnlyList<VascularAccessSizeUnitResponse> SizeUnits,
    VascularAccessAttributesResponse Attributes,
    IReadOnlyList<VascularAccessLocationResponse> Locations);
