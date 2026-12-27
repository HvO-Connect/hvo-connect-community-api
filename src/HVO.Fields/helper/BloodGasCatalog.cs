using System.Text.RegularExpressions;

namespace HVO.Fields;

// All values of the blood gas field, used for validation, PDF and app.
// Never rename or remove a key, because old protocols would become invalid. Use Deprecated instead.
public static class BloodGasCatalog
{
    public const string ContextGroup = "context";

    // The limits are wider than the ranges of common devices, so that a real value is never rejected.
    // Measured values can start with "<" or ">". Up to 2 decimals, pH up to 3.
    private const string Decimals = @"(?:[.,]\d{1,2})?";

    // Numbers up to the maximum
    private static string UpTo(string belowMax, string max) => $@"(?:{belowMax}){Decimals}|{max}(?:[.,]0{{1,2}})?";

    private static string Measured(string range) => $"^[<>]?(?:{range})$";
    private static string Signed(string range) => $"^[<>]?[+-]?(?:{range})$";
    private static string Typed(string range) => $"^(?:{range})$";

    private static readonly string R10 = UpTo(@"\d", "10");
    private static readonly string R20 = UpTo(@"\d|1\d", "20");
    private static readonly string R25 = UpTo(@"\d|1\d|2[0-4]", "25");
    private static readonly string R30 = UpTo(@"\d|[12]\d", "30");
    private static readonly string R35 = UpTo(@"\d|[12]\d|3[0-4]", "35");
    private static readonly string R40 = UpTo(@"\d|[1-3]\d", "40");
    private static readonly string R50 = UpTo(@"\d|[1-4]\d", "50");
    private static readonly string R60 = UpTo(@"\d|[1-5]\d", "60");
    private static readonly string R61 = UpTo(@"\d|[1-5]\d|60", "61");
    private static readonly string R100 = UpTo(@"\d|[1-9]\d", "100");
    private static readonly string R135 = UpTo(@"\d|[1-9]\d|1[0-2]\d|13[0-4]", "135");
    private static readonly string R150 = UpTo(@"\d|[1-9]\d|1[0-4]\d", "150");
    private static readonly string R300 = UpTo(@"\d|[1-9]\d|[12]\d{2}", "300");
    private static readonly string R315 = UpTo(@"\d|[1-9]\d|[12]\d{2}|30\d|31[0-4]", "315");
    private static readonly string R350 = UpTo(@"\d|[1-9]\d|[12]\d{2}|3[0-4]\d", "350");
    private static readonly string R1000 = UpTo(@"\d|[1-9]\d{1,2}", "1000");
    private static readonly string R1100 = UpTo(@"\d|[1-9]\d{1,2}|10\d{2}", "1100");
    private static readonly string R2000 = UpTo(@"\d|[1-9]\d{1,2}|1\d{3}", "2000");

    public sealed record Unit(string Symbol, string Pattern)
    {
        // Created once, because there are more patterns than the cache of Regex holds.
        public Regex Matcher { get; } = new(Pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }

    public sealed record Parameter(string Key, string LabelKey, string Group, IReadOnlyList<Unit> Units, bool Deprecated = false)
    {
        public Unit? FindUnit(string? symbol) =>
            symbol is null ? null : Units.FirstOrDefault(u => string.Equals(u.Symbol, symbol, StringComparison.OrdinalIgnoreCase));
    }

    public sealed record Option(string Key, string LabelKey, bool Deprecated = false);

    private static Unit U(string symbol, string pattern) => new(symbol, pattern);

    private static Parameter P(string key, string labelKey, string group, params Unit[] units) => new(key, labelKey, group, units);

    // The order is also used in the app and the PDF. The first unit is the default.
    public static readonly IReadOnlyList<Parameter> Parameters =
    [
        // Needed to understand pO2 and corrected values
        P("temperature", "BGA_PARAM_TEMPERATURE", ContextGroup, U("°C", Typed(UpTo(@"1\d|[23]\d|4[0-4]", "45")))),
        P("fio2", "BGA_PARAM_FIO2", ContextGroup, U("%", Typed(UpTo(@"2[1-9]|[3-9]\d", "100")))),
        P("o2Flow", "BGA_PARAM_O2_FLOW", ContextGroup, U("l/min", Typed(UpTo(@"\d|[1-7]\d", "80")))),

        P("ph", "BGA_PARAM_PH", "acidBase", U("", @"^[<>]?(?:[67](?:[.,]\d{1,3})?|8(?:[.,](?:[0-4]\d{0,2}|50{0,2}))?)$")),
        P("pco2", "BGA_PARAM_PCO2", "acidBase", U("mmHg", Measured(R300)), U("kPa", Measured(R40))),
        P("po2", "BGA_PARAM_PO2", "acidBase", U("mmHg", Measured(R1000)), U("kPa", Measured(R135))),
        P("hco3", "BGA_PARAM_HCO3", "acidBase", U("mmol/l", Measured(R100))),
        P("hco3Std", "BGA_PARAM_HCO3_STD", "acidBase", U("mmol/l", Measured(R100))),
        P("tco2", "BGA_PARAM_TCO2", "acidBase", U("mmol/l", Measured(R100))),
        P("beB", "BGA_PARAM_BE_B", "acidBase", U("mmol/l", Signed(R50))),
        P("beEcf", "BGA_PARAM_BE_ECF", "acidBase", U("mmol/l", Signed(R50))),
        P("anionGap", "BGA_PARAM_ANION_GAP", "acidBase", U("mmol/l", $"^[<>]?(?:-(?:{R30})|\\+?(?:{R100}))$")),

        P("so2", "BGA_PARAM_SO2", "oximetry", U("%", Measured(R100))),
        P("o2hb", "BGA_PARAM_O2HB", "oximetry", U("%", Measured(R100))),
        P("hhb", "BGA_PARAM_HHB", "oximetry", U("%", Measured(R100))),
        P("cohb", "BGA_PARAM_COHB", "oximetry", U("%", Measured(R100))),
        P("methb", "BGA_PARAM_METHB", "oximetry", U("%", Measured(R100))),
        P("hbf", "BGA_PARAM_HBF", "oximetry", U("%", Measured(R100))),
        P("hb", "BGA_PARAM_HB", "oximetry", U("g/dl", Measured(R30)), U("g/l", Measured(R300)), U("mmol/l", Measured(R20))),
        P("hct", "BGA_PARAM_HCT", "oximetry", U("%", Measured(R100))),

        P("na", "BGA_PARAM_NA", "electrolytes", U("mmol/l", Measured(UpTo(@"[5-9]\d|1\d{2}|2[0-4]\d", "250")))),
        P("k", "BGA_PARAM_K", "electrolytes", U("mmol/l", Measured(R25))),
        P("cl", "BGA_PARAM_CL", "electrolytes", U("mmol/l", Measured(UpTo(@"[2-9]\d|1\d{2}|2[0-4]\d", "250")))),
        P("ica", "BGA_PARAM_ICA", "electrolytes", U("mmol/l", Measured(R10))),

        P("glucose", "BGA_PARAM_GLUCOSE", "metabolites", U("mg/dl", Measured(R1100)), U("mmol/l", Measured(R61))),
        P("lactate", "BGA_PARAM_LACTATE", "metabolites", U("mmol/l", Measured(R35)), U("mg/dl", Measured(R315))),
        P("bilirubin", "BGA_PARAM_BILIRUBIN", "metabolites", U("mg/dl", Measured(R60)), U("µmol/l", Measured(R1000))),

        // Two different values. A device prints one of them.
        P("creatinine", "BGA_PARAM_CREATININE", "renal", U("mg/dl", Measured(R25)), U("µmol/l", Measured(R2000))),
        P("urea", "BGA_PARAM_UREA", "renal", U("mg/dl", Measured(R350)), U("mmol/l", Measured(R60))),
        P("bun", "BGA_PARAM_BUN", "renal", U("mg/dl", Measured(R150))),
    ];

    // Headings of the groups
    public static readonly IReadOnlyList<Option> Groups =
    [
        new(ContextGroup, "BGA_GROUP_CONTEXT"),
        new("acidBase", "BGA_GROUP_ACID_BASE"),
        new("oximetry", "BGA_GROUP_OXIMETRY"),
        new("electrolytes", "BGA_GROUP_ELECTROLYTES"),
        new("metabolites", "BGA_GROUP_METABOLITES"),
        new("renal", "BGA_GROUP_RENAL"),
    ];

    public static readonly IReadOnlyList<Option> SampleTypes =
    [
        new("arterial", "BGA_SAMPLE_ARTERIAL"),
        new("venous", "BGA_SAMPLE_VENOUS"),
        new("capillary", "BGA_SAMPLE_CAPILLARY"),
        new("centralVenous", "BGA_SAMPLE_CENTRAL_VENOUS"),
        new("mixedVenous", "BGA_SAMPLE_MIXED_VENOUS"),
        new("umbilicalArterial", "BGA_SAMPLE_UMBILICAL_ARTERIAL"),
        new("umbilicalVenous", "BGA_SAMPLE_UMBILICAL_VENOUS"),
        // Before and after the oxygenator during ECMO
        new("ecmoPreOxygenator", "BGA_SAMPLE_ECMO_PRE_OXYGENATOR"),
        new("ecmoPostOxygenator", "BGA_SAMPLE_ECMO_POST_OXYGENATOR"),
    ];

    // The flow alone is not enough, for example 4 l/min with a nasal cannula or a mask.
    public static readonly IReadOnlyList<Option> OxygenDeliveries =
    [
        new("roomAir", "BGA_O2_ROOM_AIR"),
        new("nasalCannula", "BGA_O2_NASAL_CANNULA"),
        new("mask", "BGA_O2_MASK"),
        new("nonRebreather", "BGA_O2_NON_REBREATHER"),
        new("highFlow", "BGA_O2_HIGH_FLOW"),
        new("niv", "BGA_O2_NIV"),
        new("invasive", "BGA_O2_INVASIVE"),
    ];

    private static readonly Dictionary<string, Parameter> ParametersByKey =
        Parameters.ToDictionary(p => p.Key, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, Option> SampleTypesByKey =
        SampleTypes.ToDictionary(s => s.Key, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, Option> OxygenDeliveriesByKey =
        OxygenDeliveries.ToDictionary(o => o.Key, StringComparer.OrdinalIgnoreCase);

    public static Parameter? FindParameter(string? key) =>
        key is not null && ParametersByKey.TryGetValue(key.Trim(), out var parameter) ? parameter : null;

    public static Option? FindSampleType(string? key) =>
        key is not null && SampleTypesByKey.TryGetValue(key.Trim(), out var sampleType) ? sampleType : null;

    public static Option? FindOxygenDelivery(string? key) =>
        key is not null && OxygenDeliveriesByKey.TryGetValue(key.Trim(), out var delivery) ? delivery : null;
}
