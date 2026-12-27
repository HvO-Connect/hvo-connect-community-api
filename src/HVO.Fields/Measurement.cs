using System.Text.RegularExpressions;
using HVO.Domain;
using HVO.Domain.Data;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class Measurement(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    public override string Type => "Measurement";
    private readonly List<string> _measurement = new List<string> { "Heartrate", "Puls", "SPO2", "Temperature", "NIBP", "IBP","Sys", "Dia", "SPCO", "etCO2", "BZ", "AF" };
    public override bool ValidateTemplate()
    {
        try
        {
            if (element.Options is null || element.Name.IsNullOrWhiteSpace())
            {
                return false;
            }
            if (element.Options.Count > _measurement.Count)
            {
                return false;
            }
            var optionClasses = convertToOptionClasses();
            return optionClasses.All(x => _measurement.Contains(x.Type));

        }
        catch (Exception e)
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

            var typeCheck = valueClasses.Where(x => !x.Value.IsNullOrWhiteSpace()).All(x => optionClasses.Any(option => option.Type == x.Type));
            if (!typeCheck)
            {
                return false;
            }

            return valueClasses.All(x => x.Value.IsNullOrWhiteSpace() || Regex.IsMatch(x.Value, Regexes.GetRegexes().Find(y => y.Name == x.Type).Regex));

        }
        catch (Exception e)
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
                        for (int i = 1; i < filledElement.Value.Count; i = i + 2)
                        {
                            var value1 = valueClasses[i - 1];
                            var option1 = optionClasses[i - 1];
                            var value2 = valueClasses[i];
                            var option2 = optionClasses[i];
                            table.Cell().Row((uint)i).Column(1).Text(option1.Name).Bold().FontColor(color);
                            table.Cell().Row((uint)i).Column(2).Text(option2.Name).Bold().FontColor(color);
                            table.Cell().Row((uint)i + 1).Column(1).Text(value1.Value).FontColor(color);
                            table.Cell().Row((uint)i + 1).Column(2).Text(value2.Value).FontColor(color);
                        }

                    }));
        }
    }
}
