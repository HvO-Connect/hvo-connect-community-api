namespace HVO.Fields;

// All values of the vascular access field, used for validation, PDF and app.
// Never rename or remove a key, because old protocols would become invalid. Use Deprecated instead.
public static class VascularAccessCatalog
{
    public const string Gauge = "G";
    public const string French = "Fr";
    public const string Millimeter = "mm";

    // The limits are wider than the sizes of real devices, so that a real value is never rejected.
    public const string GaugeRegex = @"^(?:[12]\d|30)$";
    public const string FrenchRegex = @"^(?:(?:[1-9]|[12]\d)(?:[.,]\d)?|30(?:[.,]0)?)$";
    public const string NeedleLengthRegex = @"^(?:[5-9]|[1-5]\d|60)$";
    public const string LumensRegex = @"^[1-9]$";
    public const string FunctioningLumensRegex = @"^\d$";
    public const string InsertionDepthRegex = @"^(?:0[.,][5-9]|(?:[1-9]|[1-7]\d)(?:[.,]\d)?|80(?:[.,]0)?)$";

    public sealed record SizeUnit(string Unit, string Regex);

    public sealed record Location(string Key, string LabelKey, bool HasSide, bool Deprecated = false, string? HintKey = null);

    public sealed record AccessType(
        string Key,
        string LabelKey,
        IReadOnlyList<SizeUnit> SizeUnits,
        IReadOnlyList<Location> Locations,
        bool Lumens = false,
        bool Malfunction = false,
        bool Catecholamines = false,
        bool Ibp = false,
        bool InsertionDepth = false,
        bool PositionVerified = false,
        bool PortNeedle = false,
        bool Deprecated = false)
    {
        public Location? FindLocation(string? key) =>
            key is null ? null : Locations.FirstOrDefault(l => string.Equals(l.Key, key.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static readonly SizeUnit G = new(Gauge, GaugeRegex);
    private static readonly SizeUnit Fr = new(French, FrenchRegex);
    private static readonly SizeUnit Mm = new(Millimeter, NeedleLengthRegex);

    private static Location Loc(string key, string labelKey, bool hasSide = true, string? hintKey = null) =>
        new(key, labelKey, hasSide, HintKey: hintKey);

    // Every place has its own key, for example for the vein and the artery of the thigh.
    private static readonly Location DorsalHand = Loc("dorsalHand", "VASC_LOC_DORSAL_HAND");
    private static readonly Location Forearm = Loc("forearm", "VASC_LOC_FOREARM");
    private static readonly Location Antecubital = Loc("antecubital", "VASC_LOC_ANTECUBITAL");
    private static readonly Location UpperArm = Loc("upperArm", "VASC_LOC_UPPER_ARM");
    private static readonly Location DorsalFoot = Loc("dorsalFoot", "VASC_LOC_DORSAL_FOOT");
    private static readonly Location GreatSaphenousVein = Loc("greatSaphenousVein", "VASC_LOC_GREAT_SAPHENOUS_VEIN");
    private static readonly Location ExternalJugularVein = Loc("externalJugularVein", "VASC_LOC_EXTERNAL_JUGULAR_VEIN");
    private static readonly Location ScalpVein = Loc("scalpVein", "VASC_LOC_SCALP_VEIN");
    private static readonly Location BasilicVein = Loc("basilicVein", "VASC_LOC_BASILIC_VEIN");
    private static readonly Location CephalicVein = Loc("cephalicVein", "VASC_LOC_CEPHALIC_VEIN");
    private static readonly Location BrachialVein = Loc("brachialVein", "VASC_LOC_BRACHIAL_VEIN");
    private static readonly Location AxillaryVein = Loc("axillaryVein", "VASC_LOC_AXILLARY_VEIN");
    private static readonly Location PoplitealVein = Loc("poplitealVein", "VASC_LOC_POPLITEAL_VEIN");
    private static readonly Location InternalJugularVein = Loc("internalJugularVein", "VASC_LOC_INTERNAL_JUGULAR_VEIN");
    private static readonly Location SubclavianVein = Loc("subclavianVein", "VASC_LOC_SUBCLAVIAN_VEIN");
    private static readonly Location FemoralVein = Loc("femoralVein", "VASC_LOC_FEMORAL_VEIN");
    private static readonly Location BrachiocephalicVein = Loc("brachiocephalicVein", "VASC_LOC_BRACHIOCEPHALIC_VEIN");
    private static readonly Location ProximalTibia = Loc("proximalTibia", "VASC_LOC_PROXIMAL_TIBIA");
    private static readonly Location DistalTibia = Loc("distalTibia", "VASC_LOC_DISTAL_TIBIA");
    private static readonly Location ProximalHumerus = Loc("proximalHumerus", "VASC_LOC_PROXIMAL_HUMERUS");
    private static readonly Location DistalFemur = Loc("distalFemur", "VASC_LOC_DISTAL_FEMUR");
    private static readonly Location IliacCrest = Loc("iliacCrest", "VASC_LOC_ILIAC_CREST");
    // Outdated for children, but the field does not know the age.
    private static readonly Location Sternum = Loc("sternum", "VASC_LOC_STERNUM", hasSide: false, hintKey: "VASC_HINT_ADULTS_ONLY");
    private static readonly Location RadialArtery = Loc("radialArtery", "VASC_LOC_RADIAL_ARTERY");
    private static readonly Location UlnarArtery = Loc("ulnarArtery", "VASC_LOC_ULNAR_ARTERY");
    private static readonly Location BrachialArtery = Loc("brachialArtery", "VASC_LOC_BRACHIAL_ARTERY");
    private static readonly Location AxillaryArtery = Loc("axillaryArtery", "VASC_LOC_AXILLARY_ARTERY");
    private static readonly Location FemoralArtery = Loc("femoralArtery", "VASC_LOC_FEMORAL_ARTERY");
    private static readonly Location DorsalisPedisArtery = Loc("dorsalisPedisArtery", "VASC_LOC_DORSALIS_PEDIS_ARTERY");
    private static readonly Location PosteriorTibialArtery = Loc("posteriorTibialArtery", "VASC_LOC_POSTERIOR_TIBIAL_ARTERY");
    private static readonly Location SuperficialTemporalArtery = Loc("superficialTemporalArtery", "VASC_LOC_SUPERFICIAL_TEMPORAL_ARTERY");
    private static readonly Location ChestWall = Loc("chestWall", "VASC_LOC_CHEST_WALL");
    private static readonly Location Umbilicus = Loc("umbilicus", "VASC_LOC_UMBILICUS", hasSide: false);

    public static readonly IReadOnlyList<AccessType> Types =
    [
        new("pvc", "VASC_TYPE_PVC", [G],
            [DorsalHand, Forearm, Antecubital, UpperArm, DorsalFoot, GreatSaphenousVein, ExternalJugularVein, ScalpVein],
            Malfunction: true, Catecholamines: true),

        new("midline", "VASC_TYPE_MIDLINE", [G, Fr],
            [BasilicVein, CephalicVein, BrachialVein],
            Lumens: true, Catecholamines: true, InsertionDepth: true),

        new("io", "VASC_TYPE_IO", [Mm],
            [ProximalTibia, DistalTibia, ProximalHumerus, DistalFemur, IliacCrest, Sternum],
            Malfunction: true, Catecholamines: true),

        // Never with catecholamines, because they must not be given into an artery.
        new("arterial", "VASC_TYPE_ARTERIAL", [G, Fr],
            [RadialArtery, UlnarArtery, BrachialArtery, AxillaryArtery, FemoralArtery, DorsalisPedisArtery,
             PosteriorTibialArtery, SuperficialTemporalArtery],
            Malfunction: true, Ibp: true),

        new("cvc", "VASC_TYPE_CVC", [Fr, G],
            [InternalJugularVein, SubclavianVein, FemoralVein, BrachiocephalicVein, AxillaryVein, ExternalJugularVein],
            Lumens: true, Catecholamines: true, InsertionDepth: true, PositionVerified: true),

        new("picc", "VASC_TYPE_PICC", [Fr, G],
            [BasilicVein, CephalicVein, BrachialVein, AxillaryVein, ExternalJugularVein, FemoralVein,
             GreatSaphenousVein, PoplitealVein, ScalpVein],
            Lumens: true, Catecholamines: true, InsertionDepth: true, PositionVerified: true),

        new("dialysis", "VASC_TYPE_DIALYSIS", [Fr],
            [InternalJugularVein, SubclavianVein, FemoralVein],
            Lumens: true, Catecholamines: true, InsertionDepth: true, PositionVerified: true),

        // The size is the needle of the port.
        new("port", "VASC_TYPE_PORT", [G],
            [ChestWall, UpperArm],
            Lumens: true, Catecholamines: true, PortNeedle: true),

        new("venousSheath", "VASC_TYPE_VENOUS_SHEATH", [Fr],
            [InternalJugularVein, SubclavianVein, FemoralVein, Antecubital, Forearm],
            Malfunction: true, Catecholamines: true, InsertionDepth: true, PositionVerified: true),

        new("arterialSheath", "VASC_TYPE_ARTERIAL_SHEATH", [Fr],
            [FemoralArtery, RadialArtery, BrachialArtery, AxillaryArtery],
            Malfunction: true, Ibp: true, InsertionDepth: true),

        new("uvc", "VASC_TYPE_UVC", [Fr],
            [Umbilicus],
            Lumens: true, Catecholamines: true, InsertionDepth: true, PositionVerified: true),

        new("uac", "VASC_TYPE_UAC", [Fr],
            [Umbilicus],
            Malfunction: true, Ibp: true, InsertionDepth: true, PositionVerified: true),
    ];

    private static readonly Dictionary<string, AccessType> ByKey =
        Types.ToDictionary(t => t.Key, StringComparer.OrdinalIgnoreCase);

    public static AccessType? Find(string? key) =>
        key is not null && ByKey.TryGetValue(key.Trim(), out var type) ? type : null;
}
