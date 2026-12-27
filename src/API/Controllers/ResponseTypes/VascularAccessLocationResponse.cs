namespace API.Controllers.ResponseTypes;

public sealed record VascularAccessLocationResponse(string Key, string LabelKey, bool HasSide, bool Deprecated, string? HintKey);
