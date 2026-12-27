using System.Globalization;
using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

// Entry of the logbook: a vehicle, a period and a purpose. With options in the template, the purpose must be one of
// them.
// DriverName is required. DriverUserId is only set if the driver is a user of the system. The co-driver is optional.
// Only the format is checked here. ProtocolController checks whether the vehicle and the users exist.
public class VehicleTrip(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    public override string Type => "VehicleTrip";

    public override bool ValidateTemplate()
    {
        if (element.Name.IsNullOrWhiteSpace())
            return false;

        // Options must be unique and not empty.
        if (element.Options is { Count: > 0 })
        {
            var trimmed = element.Options.Select(o => o?.Trim()).ToList();
            if (trimmed.Any(o => o.IsNullOrWhiteSpace()))
                return false;
            if (trimmed.Distinct(StringComparer.Ordinal).Count() != trimmed.Count)
                return false;
        }

        return true;
    }

    public override bool ValidateFilledElements()
    {
        if (filledElement?.Value is null)
            return false;

        if (filledElement.Value.All(x => x.IsNullOrWhiteSpace()))
            return false;

        var v = VehicleTripValues.FromFilledElement(filledElement);

        var vehicleIdS = v.VehicleId;
        var vehicleLabelS = v.VehicleLabel;
        var startS = v.Start;
        var endS = v.End;
        var usageStartS = v.UsageStart;
        var usageEndS = v.UsageEnd;
        var purposeS = v.Purpose;
        var driverUserIdS = v.DriverUserId;
        var driverNameS = v.DriverName;
        var coDriverUserIdS = v.CoDriverUserId;
        var coDriverNameS = v.CoDriverName;

        if (vehicleIdS.IsNullOrWhiteSpace() || startS.IsNullOrWhiteSpace() || endS.IsNullOrWhiteSpace()
            || usageStartS.IsNullOrWhiteSpace() || usageEndS.IsNullOrWhiteSpace() || purposeS.IsNullOrWhiteSpace()
            || driverNameS.IsNullOrWhiteSpace())
            return false;

        if (!Guid.TryParse(vehicleIdS, out _))
            return false;

        // With options, the purpose must be one of them.
        if (element.Options is { Count: > 0 }
            && !element.Options.Any(o => string.Equals(o?.Trim(), purposeS, StringComparison.Ordinal)))
            return false;

        // The PDF needs a name, not an id.
        if (vehicleLabelS.IsNullOrWhiteSpace())
            return false;

        if (!driverUserIdS.IsNullOrWhiteSpace() && !Guid.TryParse(driverUserIdS, out _))
            return false;

        if (!int.TryParse(startS, NumberStyles.Integer, CultureInfo.InvariantCulture, out var start))
            return false;

        if (!int.TryParse(endS, NumberStyles.Integer, CultureInfo.InvariantCulture, out var end))
            return false;

        if (end < start)
            return false;

        if (!LocalDateTimeParser.TryParseDateTimeLenient(usageStartS, out var usageStart))
            return false;

        if (!LocalDateTimeParser.TryParseDateTimeLenient(usageEndS, out var usageEnd))
            return false;

        if (usageEnd < usageStart)
            return false;

        if (!coDriverUserIdS.IsNullOrWhiteSpace())
        {
            if (!Guid.TryParse(coDriverUserIdS, out _))
                return false;
            // A co-driver with an id also needs a name.
            if (coDriverNameS.IsNullOrWhiteSpace())
                return false;
        }

        return true;
    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is not { Value: not null })
            return;

        var v = VehicleTripValues.FromFilledElement(filledElement);

        var vehicleDisplay = v.VehicleLabel;
        var startS = v.Start;
        var endS = v.End;
        var usageStartS = v.UsageStart;
        var usageEndS = v.UsageEnd;
        var purpose = v.Purpose;
        var driverDisplay = v.DriverName;
        var coDriverDisplay = v.CoDriverName;

        var startDisplay = startS.IsNullOrWhiteSpace() ? "—" : startS + " km";
        var endDisplay = endS.IsNullOrWhiteSpace() ? "—" : endS + " km";
        var diffDisplay = "—";

        if (!startS.IsNullOrWhiteSpace() && !endS.IsNullOrWhiteSpace() &&
            int.TryParse(startS, NumberStyles.Integer, CultureInfo.InvariantCulture, out var start) &&
            int.TryParse(endS, NumberStyles.Integer, CultureInfo.InvariantCulture, out var end))
        {
            diffDisplay = (end - start).ToString(CultureInfo.InvariantCulture) + " km";
        }

        var usageStartDisplay = usageStartS.IsNullOrWhiteSpace() ? "—" : LocalDateTimeParser.DisplayDateTime(usageStartS);
        var usageEndDisplay = usageEndS.IsNullOrWhiteSpace() ? "—" : LocalDateTimeParser.DisplayDateTime(usageEndS);

        ComposeLabelAbove(container, color, body =>
            body.Border((float)0.5)
                .BorderColor(color)
                .ShrinkVertical()
                .Padding(3)
                .Column(c =>
                {
                    if (!string.IsNullOrWhiteSpace(vehicleDisplay))
                        c.Item().Text($"{Loc("VEHICLETRIP_VEHICLE")}: {vehicleDisplay}").FontColor(color);
                    c.Item().Text($"{Loc("VEHICLETRIP_USAGE_START")}: {usageStartDisplay}").FontColor(color);
                    c.Item().Text($"{Loc("VEHICLETRIP_USAGE_END")}: {usageEndDisplay}").FontColor(color);
                    if (!string.IsNullOrWhiteSpace(purpose))
                        c.Item().Text($"{Loc("VEHICLETRIP_PURPOSE")}: {purpose}").FontColor(color);
                    c.Item().Text($"{Loc("VEHICLETRIP_START")}: {startDisplay}").FontColor(color);
                    c.Item().Text($"{Loc("VEHICLETRIP_END")}: {endDisplay}").FontColor(color);
                    c.Item().Text($"{Loc("VEHICLETRIP_DRIVEN_KM")}: {diffDisplay}").FontColor(color);
                    if (!string.IsNullOrWhiteSpace(driverDisplay))
                        c.Item().Text($"{Loc("VEHICLETRIP_DRIVER")}: {driverDisplay}").FontColor(color);
                    if (!string.IsNullOrWhiteSpace(coDriverDisplay))
                        c.Item().Text($"{Loc("VEHICLETRIP_CODRIVER")}: {coDriverDisplay}").FontColor(color);
                }));
    }
}
