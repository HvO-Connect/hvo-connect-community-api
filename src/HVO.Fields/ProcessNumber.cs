using HVO.Domain;
using Quartz.Util;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class ProcessNumber(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    public override string Type => "ProcessNumber";
    public override bool ValidateTemplate()
    {
        return !element.Name.IsNullOrWhiteSpace();
    }

    public override bool ValidateFilledElements()
    {
        if (filledElement is null)
        {
            return false;
        }
        if (filledElement.Value.Count > 1)
        {
            return false;
        }
        if (filledElement.Value.FirstOrDefault().IsNullOrWhiteSpace())
        {
            return CheckMandeatory();
        }

        return ValidateByRegex(filledElement!.Value.FirstOrDefault());
    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is { Value: not null })
        {
            container.Column(column =>
            {
                column.Item()
                    .Row(row =>
                    {
                        row.Spacing(5);
                        row.RelativeItem().Text(element.Name).Bold().FontColor(color);
                        row.RelativeItem(2)
                            .Border((float)0.5)
                            .BorderColor(color)
                            .ShrinkVertical()
                            .Padding(3)
                            .Text(filledElement.Value.FirstOrDefault()).FontColor(color);
                    });
            });
        }
    }
}
