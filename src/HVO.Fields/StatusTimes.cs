using System.Text.Json;
using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class StatusTimes(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    public override string Type => "StatusTimes";

    // Always part of the field
    private static readonly List<(string LocKey, string Type)> FixedStatuses = new()
    {
        ("STATUSTIMES_STATUS3", "Status3"),
        ("STATUSTIMES_STATUS4", "Status4"),
        ("STATUSTIMES_STATUS7", "Status7"),
        ("STATUSTIMES_STATUS8", "Status8"),
        ("STATUSTIMES_EINSATZENDE", "Einsatzende"),
    };

    // Can be added in the template
    private readonly List<string> _allowedExtraOptions = new() { "Alarmzeit", "Datum" };

    public override bool ValidateTemplate()
    {
        try
        {
            if (element.Name.IsNullOrWhiteSpace())
            {
                return false;
            }
            if (element.Options is null)
            {
                return true;
            }
            if (element.Options.Count > _allowedExtraOptions.Count)
            {
                return false;
            }
            var optionClasses = convertToOptionClasses();
            if (!optionClasses.All(x => _allowedExtraOptions.Contains(x.Type)))
            {
                return false;
            }
            return optionClasses.Select(x => x.Type).Distinct().Count() == optionClasses.Count;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // If the field is not required, only the alarm time and the date stay required. The status times are optional,
    // because a mission can be cancelled early.
    private static readonly HashSet<string> CoreStatusTypes = new() { "Alarmzeit", "Datum" };

    private bool IsMandatoryButDeactivated()
    {
        return element.Mandatory == true &&
               ((filledElement?.DeactivateMandatory == true && element.AbleToDeactivateMandatory == true)
                || filledElement?.MandatoryDeactivatedByRuleset == true
                || filledElement?.HiddenByRuleset == true);
    }

    public override bool ValidateFilledElements()
    {
        try
        {
            if (filledElement is null)
            {
                return false;
            }

            var optionClasses = element.Options is null ? new List<OptionClass>() : convertToOptionClasses();
            var expectedTypes = FixedStatuses.Select(f => f.Type).Concat(optionClasses.Select(o => o.Type)).ToHashSet();

            var valueByType = new Dictionary<string, ValueClass?>();
            foreach (var raw in filledElement.Value)
            {
                if (raw.IsNullOrWhiteSpace())
                {
                    continue;
                }
                var vc = JsonSerializer.Deserialize<ValueClass>(raw);
                if (vc?.Type is null || !expectedTypes.Contains(vc.Type) || !valueByType.TryAdd(vc.Type, vc))
                {
                    return false;
                }
            }

            var mandatory = CheckMandeatory();
            var mandatoryDeactivated = !mandatory && IsMandatoryButDeactivated();

            foreach (var type in expectedTypes)
            {
                valueByType.TryGetValue(type, out var vc);
                var requiredForType = mandatory || (mandatoryDeactivated && CoreStatusTypes.Contains(type));
                if (!IsValidIsoValue(vc?.Value, requiredForType))
                {
                    return false;
                }
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool IsValidIsoValue(string? value, bool mandatory)
    {
        if (value.IsNullOrWhiteSpace())
        {
            return !mandatory;
        }
        return LocalDateTimeParser.IsAcceptedValue(value);
    }

    private static string FormatValue(ValueClass? value)
    {
        if (value is null || value.Value.IsNullOrWhiteSpace())
        {
            return string.Empty;
        }

        return value.Type == "Datum"
            ? LocalDateTimeParser.DisplayDate(value.Value)
            : LocalDateTimeParser.DisplayTime(value.Value);
    }

    private string LabelFor(string type, string? customName)
    {
        if (!customName.IsNullOrWhiteSpace())
        {
            return customName!;
        }
        if (type == "Alarmzeit")
        {
            return Loc("STATUSTIMES_ALARMZEIT");
        }
        if (type == "Datum")
        {
            return Loc("STATUSTIMES_DATUM");
        }
        var match = FixedStatuses.FirstOrDefault(f => f.Type == type);
        return match.LocKey is not null ? Loc(match.LocKey) : type;
    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is not { Value: not null })
        {
            return;
        }

        var optionClasses = element.Options is null ? new List<OptionClass>() : convertToOptionClasses();

        var byType = new Dictionary<string, ValueClass?>();
        foreach (var raw in filledElement.Value)
        {
            if (raw.IsNullOrWhiteSpace())
            {
                continue;
            }
            ValueClass? vc;
            try
            {
                vc = JsonSerializer.Deserialize<ValueClass>(raw);
            }
            catch
            {
                continue;
            }
            if (vc?.Type is not null)
            {
                byType[vc.Type] = vc;
            }
        }

        // Alarm time and date are only shown if they have a value.
        var alarmzeit = byType.GetValueOrDefault("Alarmzeit");
        var datum = byType.GetValueOrDefault("Datum");
        var hasAlarmzeit = !alarmzeit?.Value.IsNullOrWhiteSpace() ?? false;
        var hasDatum = !datum?.Value.IsNullOrWhiteSpace() ?? false;
        var hasTopRow = hasAlarmzeit || hasDatum;

        ComposeLabelAbove(container, color, body =>
            body.Border((float)0.5)
                .BorderColor(Colors.Black)
                .ShrinkVertical()
                .Padding(3)
                .Column(column =>
                {

                    if (hasTopRow)
                    {
                        column.Item().Row(row =>
                        {
                            if (hasAlarmzeit)
                            {
                                var name = optionClasses.FirstOrDefault(o => o.Type == "Alarmzeit")?.Name;
                                row.RelativeItem().Text($"{LabelFor("Alarmzeit", name)}: {FormatValue(alarmzeit)}").FontColor(color);
                            }
                            if (hasDatum)
                            {
                                var name = optionClasses.FirstOrDefault(o => o.Type == "Datum")?.Name;
                                row.RelativeItem().Text($"{LabelFor("Datum", name)}: {FormatValue(datum)}").FontColor(color);
                            }
                        });

                        column.Item().PaddingVertical(3).LineHorizontal((float)0.5).LineColor(color);
                    }

                    foreach (var (locKey, type) in FixedStatuses)
                    {
                        var value = byType.GetValueOrDefault(type);
                        column.Item().Text($"{Loc(locKey)}: {FormatValue(value)}").FontColor(color);
                    }
                }));
    }
}
