namespace API.Controllers.ResponseTypes;

// The first unit is the default.
public sealed record BloodGasParameterResponse(
    string Key,
    string LabelKey,
    string Group,
    bool Deprecated,
    IReadOnlyList<BloodGasUnitResponse> Units);
