using System.Text.RegularExpressions;
using HVO.Domain;
using HVO.Domain.Data;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class AlarmAutofill(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    public override string Type => "AlarmAutofill";

    private readonly List<string> _allowed = new List<string>
    {
        "ID",
        "Meldetext",
        "Stichwort",
        "Alarmzeit",
        "Adresse",
        "Patientenname",
        "Fahrzeuge"
    };

    public override bool ValidateTemplate()
    {
        try
        {
            if (element.Options is null || element.Name.IsNullOrWhiteSpace())
            {
                return false;
            }
            if (element.Options.Count > _allowed.Count)
            {
                return false;
            }
            var optionClasses = convertToOptionClasses();
            return optionClasses.All(x => _allowed.Contains(x.Type));
        }
        catch (Exception)
        {
            return false;
        }
    }

    public override bool ValidateFilledElements()
    {
        try
        {
            if (filledElement is null)
            {
                return false;
            }
            if (filledElement.Value.All(v => v.IsNullOrWhiteSpace()))
            {
                return !CheckMandeatory();
            }
            var valueClasses = convertToValueClasses();
            var optionClasses = convertToOptionClasses();
            if (optionClasses.Count != valueClasses.Count)
            {
                return false;
            }
            if (!valueClasses.FirstOrDefault()!.Name.IsNullOrWhiteSpace())
            {
                if (!valueClasses.All(x => optionClasses.Any(option => option.Name == x.Name)))
                {
                    return false;
                }
            }
            var anyFilled = valueClasses.Any(x => !x.Value.IsNullOrWhiteSpace());
            if (!anyFilled && CheckMandeatory())
            {
                return false;
            }
            var typeCheck = valueClasses.All(x => optionClasses.Any(option => option.Type == x.Type));
            if (!typeCheck)
            {
                return false;
            }

            foreach (var vc in valueClasses)
            {
                if (vc.Type == "Alarmzeit" && !vc.Value.IsNullOrWhiteSpace()
                    && !LocalDateTimeParser.IsAcceptedValue(vc.Value))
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

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is { Value: not null })
        {
            var valueClasses = convertToValueClasses();
            var optionClasses = convertToOptionClasses();

            static string FormatAlarmValue(ValueClass value)
            {
                return value.Type == "Alarmzeit"
                    ? LocalDateTimeParser.DisplayDateTime(value.Value)
                    : value.Value;
            }

            ComposeLabelAbove(container, color, body =>
                body.Border((float)0.5)
                    .BorderColor(Colors.Black)
                    .ShrinkVertical()
                    .Padding(3)
                    .Table(table =>
                    {
                        table.ColumnsDefinition(tableColumnsDefinitionDescriptor =>
                        {
                            tableColumnsDefinitionDescriptor.RelativeColumn();
                            tableColumnsDefinitionDescriptor.RelativeColumn();
                        });

                        for (int i = 0; i < valueClasses.Count; i++)
                        {
                            var value = valueClasses[i];
                            var option = optionClasses[i];
                            var displayValue = FormatAlarmValue(value);

                            table.Cell().Row((uint)(i * 2 + 1)).Column(1).Text(option.Name).Bold().FontColor(color);
                            table.Cell().Row((uint)(i * 2 + 1)).Column(2).Text("").FontColor(color);

                            table.Cell().Row((uint)(i * 2 + 2)).Column(1).Text(displayValue).FontColor(color);
                            table.Cell().Row((uint)(i * 2 + 2)).Column(2).Text("").FontColor(color);
                        }
                    }));
        }
    }
}
