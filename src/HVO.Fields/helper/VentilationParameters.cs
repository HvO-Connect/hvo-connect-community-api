namespace HVO.Fields;

// Parameters of the ventilation in the order of the PDF. The limits are in Regexes, so that the app also has them
// offline.
public static class VentilationParameters
{
    public sealed record Parameter(string Key, string RegexName, string LocKey);

    public const string Pinsp = "pinsp";
    public const string DeltaPinsp = "deltaPinsp";

    public static readonly IReadOnlyList<Parameter> All =
    [
        new("af", "VentAF", "VENT_AF"),
        new("vt", "VentVt", "VENT_VT"),
        new("ti", "VentTi", "VENT_TI"),
        new("te", "VentTe", "VENT_TE"),
        new("ie", "VentIE", "VENT_IE"),
        new("fio2", "VentFiO2", "VENT_FIO2"),
        new("peep", "VentPeep", "VENT_PEEP"),
        // Two parameters, because devices use different reference values.
        new(Pinsp, "VentPinsp", "VENT_PINSP"),
        new(DeltaPinsp, "VentDeltaPinsp", "VENT_DELTA_PINSP"),
        new("deltaPsupp", "VentDeltaPsupp", "VENT_DELTA_PSUPP"),
        new("pmax", "VentPmax", "VENT_PMAX"),
        new("flow", "VentFlow", "VENT_FLOW"),
        // In Hz, so that it is not confused with the normal rate per minute.
        new("fhf", "VentFhf", "VENT_FHF"),
        new("amplitude", "VentAmplitude", "VENT_AMPLITUDE"),
        new("map", "VentMap", "VENT_MAP"),
    ];

    private static readonly Dictionary<string, Parameter> ByKey =
        All.ToDictionary(p => p.Key, StringComparer.OrdinalIgnoreCase);

    public static Parameter? Find(string? key) =>
        key is not null && ByKey.TryGetValue(key.Trim(), out var parameter) ? parameter : null;
}
