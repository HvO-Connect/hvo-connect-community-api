using HVO.Domain;
using Quartz.Util;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class Singleselect(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    public override string Type => "Singleselect";
    public override bool ValidateTemplate()
    {
        if (element.Options is not null)
        {
            return !element.Name.IsNullOrWhiteSpace() && element.Options.Count > 0;
        }

        return false;
    }

    public override bool ValidateFilledElements()
    {
        if (filledElement?.Value is null)
        {
            return false;
        }
        if (filledElement.Value.FirstOrDefault().IsNullOrWhiteSpace())
        {
            return !CheckMandeatory();
        }
        if (element.OwnText is not null && element.OwnText == true)
        {
            return filledElement.Value.Count == 1 && element.Options != null;
        }
        return filledElement.Value.Count == 1 && element.Options != null && element.Options.Contains(filledElement.Value.FirstOrDefault()!);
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

