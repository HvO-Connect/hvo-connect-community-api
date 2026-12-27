using System.Globalization;
using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using System.Resources;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class Odometer(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    public override string Type => "Odometer";

    public override bool ValidateTemplate()
    {
        return !element.Name.IsNullOrWhiteSpace() && element.Options is { Count: > 0 };
    }

    public override bool ValidateFilledElements()
    {
        if (filledElement?.Value is null)
            return false;

        if (filledElement.Value.All(x => x.IsNullOrWhiteSpace()))
            return false;

        var values = convertToValueClasses();
        var startS = values.FirstOrDefault(v => string.Equals(v?.Type, "Start", StringComparison.OrdinalIgnoreCase))?.Value;
        var endS = values.FirstOrDefault(v => string.Equals(v?.Type, "End", StringComparison.OrdinalIgnoreCase))?.Value;
        var vehicleS = values.FirstOrDefault(v => string.Equals(v?.Type, "Vehicle", StringComparison.OrdinalIgnoreCase))?.Value;

        startS = startS?.Trim();
        endS = endS?.Trim();
        vehicleS = vehicleS?.Trim();

        if (startS.IsNullOrWhiteSpace() || endS.IsNullOrWhiteSpace() || vehicleS.IsNullOrWhiteSpace())
            return false;

        var allowed = element.Options?.Select(o => o?.Trim()).Where(o => o != null).ToList() ?? new List<string>();
        if (!allowed.Contains(vehicleS))
            return false;

        if (!startS.IsNullOrWhiteSpace() && !int.TryParse(startS, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            return false;

        if (!endS.IsNullOrWhiteSpace() && !int.TryParse(endS, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            return false;

        if (!startS.IsNullOrWhiteSpace() && !endS.IsNullOrWhiteSpace())
        {
            var start = int.Parse(startS!, CultureInfo.InvariantCulture);
            var end = int.Parse(endS!, CultureInfo.InvariantCulture);
            if (end < start)
                return false;
        }

        return true;
    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is not { Value: not null })
            return;

        var values = convertToValueClasses();
        var startS = values.FirstOrDefault(v => string.Equals(v?.Type, "Start", StringComparison.OrdinalIgnoreCase))?.Value;
        var endS = values.FirstOrDefault(v => string.Equals(v?.Type, "End", StringComparison.OrdinalIgnoreCase))?.Value;
        var vehicleS = values.FirstOrDefault(v => string.Equals(v?.Type, "Vehicle", StringComparison.OrdinalIgnoreCase))?.Value;

        var startDisplay = startS.IsNullOrWhiteSpace() ? "—" : startS + " km";
        var endDisplay = endS.IsNullOrWhiteSpace() ? "—" : endS + " km";
        var vehicleDisplay = vehicleS.IsNullOrWhiteSpace() ? null : vehicleS;
        var diffDisplay = "—";

        if (!startS.IsNullOrWhiteSpace() && !endS.IsNullOrWhiteSpace() &&
            int.TryParse(startS, NumberStyles.Integer, CultureInfo.InvariantCulture, out var start) &&
            int.TryParse(endS, NumberStyles.Integer, CultureInfo.InvariantCulture, out var end))
        {
            diffDisplay = (end - start).ToString(CultureInfo.InvariantCulture) + " km";
        }

        ComposeLabelAbove(container, color, body =>
            body.Border((float)0.5)
                .BorderColor(color)
                .ShrinkVertical()
                .Padding(3)
                .Column(c =>
                {
                    if (!string.IsNullOrWhiteSpace(vehicleDisplay))
                        c.Item().Text($"{Loc("ODOMETER_VEHICLE")}: {vehicleDisplay}").FontColor(color);
                    c.Item().Text($"{Loc("ODOMETER_START")}: {startDisplay}").FontColor(color);
                    c.Item().Text($"{Loc("ODOMETER_END")}: {endDisplay}").FontColor(color);
                    c.Item().Text($"{Loc("ODOMETER_DRIVEN_KM")}: {diffDisplay}").FontColor(color);
                }));
    }
}
