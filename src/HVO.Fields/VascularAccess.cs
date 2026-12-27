using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

// Vascular accesses, one JSON entry each: {"type", "location", "side", "size", "sizeUnit", "lumens",
// "functioningLumens", "insertionDepth", "placedAt"} and flags.
// VascularAccessCatalog defines what each type supports.
public class VascularAccess(Element element, FilledElements? filledElement, bool? draft)
    : Fields(element, filledElement, draft)
{
    public override string Type => "VascularAccess";
    public override bool PreferFullWidth => true;

    private const string AccessTypeOption = "AccessType";

    private const string TypeKey = "type";
    private const string LocationKey = "location";
    private const string SideKey = "side";
    private const string SizeKey = "size";
    private const string SizeUnitKey = "sizeUnit";
    private const string LumensKey = "lumens";
    private const string FunctioningLumensKey = "functioningLumens";
    private const string InsertionDepthKey = "insertionDepth";
    private const string PlacedAtKey = "placedAt";

    private const string MalfunctionFlag = "malfunction";
    private const string CatecholaminesFlag = "catecholamines";
    private const string IbpFlag = "ibp";
    private const string PositionVerifiedFlag = "positionVerified";
    private const string PortNeedleFlag = "portNeedle";
    private const string RemovedFlag = "removed";
    private const string LimitedAsepsisFlag = "limitedAsepsis";

    private const string SideLeft = "left";
    private const string SideRight = "right";

    private static readonly Dictionary<string, string> StringKeys = new[]
        { TypeKey, LocationKey, SideKey, SizeKey, SizeUnitKey, LumensKey, FunctioningLumensKey, InsertionDepthKey, PlacedAtKey }
        .ToDictionary(k => k, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, string> FlagKeys = new[]
        { MalfunctionFlag, CatecholaminesFlag, IbpFlag, PositionVerifiedFlag, PortNeedleFlag, RemovedFlag, LimitedAsepsisFlag }
        .ToDictionary(k => k, StringComparer.OrdinalIgnoreCase);

    // Whether the type supports the flag
    private static readonly Dictionary<string, Func<VascularAccessCatalog.AccessType, bool>> FlagApplicable = new(StringComparer.Ordinal)
    {
        [MalfunctionFlag] = t => t.Malfunction,
        [CatecholaminesFlag] = t => t.Catecholamines,
        [IbpFlag] = t => t.Ibp,
        [PositionVerifiedFlag] = t => t.PositionVerified,
        [PortNeedleFlag] = t => t.PortNeedle,
        [RemovedFlag] = _ => true,
        [LimitedAsepsisFlag] = _ => true,
    };

    // Order in the PDF
    private static readonly (string Flag, string LocKey)[] FlagNotes =
    [
        (CatecholaminesFlag, "VASC_NOTE_CATECHOLAMINES"),
        (IbpFlag, "VASC_NOTE_IBP"),
        (PortNeedleFlag, "VASC_NOTE_PORT_NEEDLE"),
        (PositionVerifiedFlag, "VASC_NOTE_POSITION_VERIFIED"),
        (LimitedAsepsisFlag, "VASC_NOTE_LIMITED_ASEPSIS"),
        (MalfunctionFlag, "VASC_NOTE_MALFUNCTION"),
        (RemovedFlag, "VASC_NOTE_REMOVED"),
    ];

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed class AccessEntry
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Flags { get; } = new(StringComparer.Ordinal);
        public DateTime? PlacedAt { get; set; }

        public string? Get(string key) => Values.GetValueOrDefault(key);
    }

    public override bool ValidateTemplate()
    {
        try
        {
            return !element.Name.IsNullOrWhiteSpace() && TryParseAllowedTypes(out _);
        }
        catch { return false; }
    }

    public override bool ValidateFilledElements()
    {
        try
        {
            if (filledElement is null)
                return false;

            if (filledElement.Value.All(v => v.IsNullOrWhiteSpace()))
                return !CheckMandeatory();

            if (!TryParseAllowedTypes(out var allowedTypes))
                return false;

            foreach (var raw in filledElement.Value.Where(v => !v.IsNullOrWhiteSpace()))
            {
                if (!TryParseEntry(raw!, out var entry) || !IsValidEntry(entry, allowedTypes))
                    return false;
            }

            return true;
        }
        catch { return false; }
    }

    // Without options, all types are allowed.
    private bool TryParseAllowedTypes(out HashSet<string> allowedTypes)
    {
        allowedTypes = new HashSet<string>(StringComparer.Ordinal);

        if (element.Options is not { Count: > 0 })
        {
            allowedTypes.UnionWith(VascularAccessCatalog.Types.Select(t => t.Key));
            return true;
        }

        foreach (var raw in element.Options)
        {
            if (raw.IsNullOrWhiteSpace())
                return false;

            var option = JsonSerializer.Deserialize<OptionClass>(raw, JsonOptions);
            if (option is null || !string.Equals(option.Type?.Trim(), AccessTypeOption, StringComparison.OrdinalIgnoreCase))
                return false;

            var type = VascularAccessCatalog.Find(option.Name);
            if (type is null || !allowedTypes.Add(type.Key))
                return false;
        }

        return true;
    }

    private static bool TryParseEntry(string raw, out AccessEntry entry)
    {
        entry = new AccessEntry();

        using var doc = JsonDocument.Parse(raw);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            return false;

        foreach (var property in doc.RootElement.EnumerateObject())
        {
            if (StringKeys.TryGetValue(property.Name, out var stringKey))
            {
                // Null and "" mean that nothing was entered.
                if (property.Value.ValueKind == JsonValueKind.Null)
                    continue;
                // Numbers are sent as strings.
                if (property.Value.ValueKind != JsonValueKind.String)
                    return false;

                var value = property.Value.GetString()!.Trim();
                if (value.Length == 0)
                    continue;

                if (stringKey == PlacedAtKey)
                {
                    if (!LocalDateTimeParser.TryParseDateTimeOrDate(value, out var placedAt))
                        return false;
                    entry.PlacedAt = placedAt;
                }

                entry.Values[stringKey] = value;
                continue;
            }

            if (FlagKeys.TryGetValue(property.Name, out var flagKey))
            {
                if (property.Value.ValueKind == JsonValueKind.Null || property.Value.ValueKind == JsonValueKind.False)
                    continue;
                if (property.Value.ValueKind != JsonValueKind.True)
                    return false;

                entry.Flags.Add(flagKey);
                continue;
            }

            return false; // Unknown value
        }

        return true;
    }

    private static bool IsValidEntry(AccessEntry entry, HashSet<string> allowedTypes)
    {
        var type = VascularAccessCatalog.Find(entry.Get(TypeKey));
        if (type is null || !allowedTypes.Contains(type.Key))
            return false;

        var location = type.FindLocation(entry.Get(LocationKey));
        if (location is null)
            return false;

        var side = entry.Get(SideKey);
        if (side is not null && (!location.HasSide || !IsSide(side)))
            return false;

        if (!IsValidSize(entry, type))
            return false;

        var lumens = entry.Get(LumensKey);
        var functioningLumens = entry.Get(FunctioningLumensKey);
        if ((lumens is not null || functioningLumens is not null) && !type.Lumens)
            return false;
        if (lumens is not null && !Regex.IsMatch(lumens, VascularAccessCatalog.LumensRegex))
            return false;
        if (functioningLumens is not null)
        {
            // Working lumens need the total number.
            if (lumens is null || !Regex.IsMatch(functioningLumens, VascularAccessCatalog.FunctioningLumensRegex))
                return false;
            if (int.Parse(functioningLumens, CultureInfo.InvariantCulture) > int.Parse(lumens, CultureInfo.InvariantCulture))
                return false;
        }

        var insertionDepth = entry.Get(InsertionDepthKey);
        if (insertionDepth is not null && (!type.InsertionDepth || !Regex.IsMatch(insertionDepth, VascularAccessCatalog.InsertionDepthRegex)))
            return false;

        return entry.Flags.All(flag => FlagApplicable[flag](type));
    }

    private static bool IsValidSize(AccessEntry entry, VascularAccessCatalog.AccessType type)
    {
        var size = entry.Get(SizeKey);
        var unitValue = entry.Get(SizeUnitKey);

        VascularAccessCatalog.SizeUnit? unit = null;
        if (unitValue is not null)
        {
            unit = type.SizeUnits.FirstOrDefault(u => string.Equals(u.Unit, unitValue, StringComparison.OrdinalIgnoreCase));
            if (unit is null)
                return false;
        }

        if (size is null)
            return true;

        // If a type has two units, one must be selected.
        unit ??= type.SizeUnits.Count == 1 ? type.SizeUnits[0] : null;
        return unit is not null && Regex.IsMatch(size, unit.Regex);
    }

    private static bool IsSide(string value) =>
        string.Equals(value, SideLeft, StringComparison.OrdinalIgnoreCase)
        || string.Equals(value, SideRight, StringComparison.OrdinalIgnoreCase);

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is not { Value: not null }) return;

        var entries = new List<AccessEntry>();
        foreach (var raw in filledElement.Value.Where(v => !v.IsNullOrWhiteSpace()))
        {
            try
            {
                if (TryParseEntry(raw!, out var entry))
                    entries.Add(entry);
            }
            catch (JsonException) { /* Values that can't be read are skipped, so that the PDF still works. */ }
        }

        if (entries.Count == 0) return;

        var rows = entries.Select(BuildRow).ToList();

        // Only shown if at least one access has a value.
        var showSize = rows.Any(r => r.Size.Length > 0);
        var showLumens = rows.Any(r => r.Lumens.Length > 0);
        var showDepth = rows.Any(r => r.Depth.Length > 0);
        var showPlaced = rows.Any(r => r.Placed.Length > 0);
        var showNotes = rows.Any(r => r.Notes.Length > 0);

        container.Column(col =>
        {
            col.Item().Text(element.Name).Bold().FontColor(color);

            col.Item().PaddingTop(4).Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.RelativeColumn(2.2f);
                    cols.RelativeColumn(2.2f);
                    if (showSize) cols.RelativeColumn();
                    if (showLumens) cols.RelativeColumn(1.3f);
                    if (showDepth) cols.RelativeColumn();
                    if (showPlaced) cols.RelativeColumn(1.6f);
                    if (showNotes) cols.RelativeColumn(2.4f);
                });

                table.Header(header =>
                {
                    void Head(string locKey) =>
                        header.Cell().Element(HeaderCell).Text(Loc(locKey)).Bold().FontSize(7).FontColor(color);

                    Head("VASC_COL_TYPE");
                    Head("VASC_COL_LOCATION");
                    if (showSize) Head("VASC_COL_SIZE");
                    if (showLumens) Head("VASC_COL_LUMENS");
                    if (showDepth) Head("VASC_COL_DEPTH");
                    if (showPlaced) Head("VASC_COL_PLACED");
                    if (showNotes) Head("VASC_COL_NOTES");
                });

                foreach (var row in rows)
                {
                    void Cell(string text) =>
                        table.Cell().Element(BodyCell).Text(text).FontSize(7).FontColor(color);

                    Cell(row.Type);
                    Cell(row.Location);
                    if (showSize) Cell(row.Size);
                    if (showLumens) Cell(row.Lumens);
                    if (showDepth) Cell(row.Depth);
                    if (showPlaced) Cell(row.Placed);
                    if (showNotes) Cell(row.Notes);
                }
            });
        });
    }

    private sealed record Row(string Type, string Location, string Size, string Lumens, string Depth, string Placed, string Notes);

    private Row BuildRow(AccessEntry entry)
    {
        var typeKey = entry.Get(TypeKey) ?? string.Empty;
        var type = VascularAccessCatalog.Find(typeKey);
        var location = type?.FindLocation(entry.Get(LocationKey));

        var typeText = type is null ? typeKey : Loc(type.LabelKey);
        var locationText = location is null ? entry.Get(LocationKey) ?? string.Empty : Loc(location.LabelKey);

        var side = entry.Get(SideKey);
        if (side is not null)
        {
            var sideKey = string.Equals(side, SideLeft, StringComparison.OrdinalIgnoreCase) ? "VASC_SIDE_LEFT" : "VASC_SIDE_RIGHT";
            locationText = $"{locationText} {Loc(sideKey)}";
        }

        var size = entry.Get(SizeKey);
        var unit = entry.Get(SizeUnitKey) ?? (type?.SizeUnits.Count == 1 ? type.SizeUnits[0].Unit : null);
        var sizeText = size is null ? string.Empty : unit is null ? size : $"{size} {unit}";

        var lumens = entry.Get(LumensKey);
        var functioning = entry.Get(FunctioningLumensKey);
        var lumensText = lumens is null ? string.Empty
            : functioning is null ? lumens
            : $"{lumens} ({functioning} {Loc("VASC_FUNCTIONING")})";

        var depth = entry.Get(InsertionDepthKey);
        var depthText = depth is null ? string.Empty : $"{depth} cm";

        var placedText = entry.PlacedAt?.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture) ?? string.Empty;

        var notes = string.Join(", ", FlagNotes.Where(n => entry.Flags.Contains(n.Flag)).Select(n => Loc(n.LocKey)));

        return new Row(typeText, locationText, sizeText, lumensText, depthText, placedText, notes);
    }

    private static IContainer HeaderCell(IContainer c) =>
        c.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(2).PaddingRight(3);

    private static IContainer BodyCell(IContainer c) =>
        c.PaddingVertical(1.5f).PaddingRight(3);
}
