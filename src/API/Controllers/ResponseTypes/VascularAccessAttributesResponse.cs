namespace API.Controllers.ResponseTypes;

public sealed record VascularAccessAttributesResponse(
    bool Lumens,
    bool Malfunction,
    bool Catecholamines,
    bool Ibp,
    bool InsertionDepth,
    bool PositionVerified,
    bool PortNeedle);
