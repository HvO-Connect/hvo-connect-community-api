using System.Reflection;
using System.Globalization;
using System.Text.RegularExpressions;
using HVO.Domain.Data;
using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class Perfusor(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    public override string Type => "Perfusor";

    private readonly List<string> _allowed = new()
    {
        "Drug",
        "Rate",
        "RateUnit",
        "Concentration",
        "ConcentrationUnit",
        "Volume",
        "Start",
        "Stop"
    };

    public override bool ValidateTemplate()
    {
        try
        {
            if (element.Options is null || element.Name.IsNullOrWhiteSpace())
                return false;

            var optionClasses = convertToOptionClasses();
            return optionClasses.All(x => _allowed.Contains(x.Type));
        }
        catch
        {
            return false;
        }
    }

    public override bool ValidateFilledElements()
    {
        try
        {
            if (filledElement is null)
                return false;

            if (filledElement.Value.All(v => v.IsNullOrWhiteSpace()))
                return !CheckMandeatory();

            var optionClasses = convertToOptionClasses();
            var multiEntries = convertToMultipleValueClasses<PerfusorEntry>();
            if (multiEntries.Count == 0)
                return false;

            var allowedTypes = optionClasses.Select(o => (o.Type ?? string.Empty).ToLowerInvariant()).ToHashSet();

            var anyNonEmpty = multiEntries.Any(e =>
                !string.IsNullOrWhiteSpace(e.Drug) || e.Rate.HasValue || !string.IsNullOrWhiteSpace(e.RateUnit) ||
                e.Concentration.HasValue || !string.IsNullOrWhiteSpace(e.ConcentrationUnit) || e.Volume.HasValue || e.Start.HasValue || e.Stop.HasValue
                || (e.Bolus == true && e.Start.HasValue && !string.IsNullOrWhiteSpace(e.Drug) && e.Concentration.HasValue && !string.IsNullOrWhiteSpace(e.ConcentrationUnit)));

            if (!anyNonEmpty && CheckMandeatory())
                return false;

            foreach (var entry in multiEntries)
            {
                // A required field only allows the types from the options and "Bolus".
                if (element.Mandatory == true)
                {
                    if (!string.IsNullOrWhiteSpace(entry.Drug) && !allowedTypes.Contains("drug"))
                        return false;
                    if (entry.Rate.HasValue && !allowedTypes.Contains("rate"))
                        return false;
                    if (!string.IsNullOrWhiteSpace(entry.RateUnit) && !allowedTypes.Contains("rateunit"))
                        return false;
                    if (entry.Concentration.HasValue && !allowedTypes.Contains("concentration"))
                        return false;
                    if (!string.IsNullOrWhiteSpace(entry.ConcentrationUnit) && !allowedTypes.Contains("concentrationunit"))
                        return false;
                    if (entry.Volume.HasValue && !allowedTypes.Contains("volume"))
                        return false;
                    if (entry.Start.HasValue && !allowedTypes.Contains("start"))
                        return false;
                    if (entry.Stop.HasValue && !allowedTypes.Contains("stop"))
                        return false;
                }
                if (entry.Bolus == true)
                {
                    // A bolus needs drug, concentration, unit and start.
                    if (!entry.Start.HasValue)
                        return false;

                    if (string.IsNullOrWhiteSpace(entry.Drug))
                        return false;

                    if (!entry.Concentration.HasValue)
                        return false;

                    if (string.IsNullOrWhiteSpace(entry.ConcentrationUnit))
                        return false;

                    continue;
                }

                if (entry.Rate.HasValue && string.IsNullOrWhiteSpace(entry.RateUnit))
                    return false;

                if (!string.IsNullOrWhiteSpace(entry.RateUnit))
                {
                    var ru = Regexes.GetRegexes().Find(r => r.Name == "RateUnit");
                    if (ru == null || !Regex.IsMatch(entry.RateUnit, ru.Regex))
                        return false;
                }

                if (entry.Rate.HasValue && entry.Rate.Value <= 0)
                    return false;

                if (entry.Concentration.HasValue && string.IsNullOrWhiteSpace(entry.ConcentrationUnit))
                    return false;

                if (!string.IsNullOrWhiteSpace(entry.ConcentrationUnit))
                {
                    var cu = Regexes.GetRegexes().Find(r => r.Name == "ConcentrationUnit");
                    if (cu == null || !Regex.IsMatch(entry.ConcentrationUnit, cu.Regex))
                        return false;
                }

                if (entry.Concentration.HasValue && entry.Concentration.Value <= 0)
                    return false;

                if (entry.Start.HasValue && entry.Stop.HasValue && entry.Stop.Value < entry.Start.Value)
                    return false;

                if (entry.Volume.HasValue && entry.Volume.Value < 0)
                    return false;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is not { Value: not null })
            return;
            
        var optionClasses = convertToOptionClasses();
        var entriesTyped = convertToMultipleValueClasses<PerfusorEntry>();

        if (entriesTyped.Count == 0)
            return;
        var infusionEntries = entriesTyped.Where(e => e.Bolus != true).ToList();
        var bolusEntries = entriesTyped.Where(e => e.Bolus == true).ToList();

        container.Column(column =>
        {
            column.Item().Text(element.Name).Bold().FontColor(color);

            foreach (var entry in infusionEntries)
            {
                column.Item().PaddingTop(4).Border((float)0.5).BorderColor(color).Padding(6).Column(c =>
                {
                    foreach (var opt in optionClasses)
                    {
                        var display = GetEntryDisplayValue(entry, opt.Type);
                        c.Item().Text($"{opt.Name}: {display}").FontColor(color).FontSize(9);
                    }
                });
            }

            if (bolusEntries.Any())
            {
                column.Item().PaddingTop(6).Text("Bolus:").Bold().FontColor(color);
                var bolusFields = new[] { "Drug", "Concentration", "ConcentrationUnit", "Volume", "Start" };
                foreach (var entry in bolusEntries)
                {
                    column.Item().PaddingTop(4).Border((float)0.5).BorderColor(color).Padding(6).Column(c =>
                    {
                        foreach (var opt in optionClasses.Where(o => bolusFields.Any(b => string.Equals(b, o.Type, StringComparison.OrdinalIgnoreCase))))
                        {
                            var display = GetEntryDisplayValue(entry, opt.Type);
                            c.Item().Text($"{opt.Name}: {display}").FontColor(color).FontSize(9);
                        }
                    });
                }
            }
        });
    }

    private static string GetEntryDisplayValue(PerfusorEntry entry, string type)
    {
        if (string.IsNullOrWhiteSpace(type))
            return string.Empty;

        var prop = typeof(PerfusorEntry).GetProperty(type, BindingFlags.IgnoreCase | BindingFlags.Public | BindingFlags.Instance);
        if (prop != null)
        {
            var val = prop.GetValue(entry);
            if (val == null) return string.Empty;

            return val switch
            {
                DateTime dt => dt.ToString("s", CultureInfo.InvariantCulture),
                double d => d.ToString(CultureInfo.InvariantCulture),
                float f => f.ToString(CultureInfo.InvariantCulture),
                decimal m => m.ToString(CultureInfo.InvariantCulture),
                _ => val.ToString() ?? string.Empty
            };
        }

        return string.Empty;
    }
}
