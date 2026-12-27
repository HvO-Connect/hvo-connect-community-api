using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class Text(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    public override string Type => "Text";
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
        return (!filledElement.Value.FirstOrDefault().IsNullOrWhiteSpace() || !CheckMandeatory()) && ValidateByRegex(filledElement!.Value.FirstOrDefault());
    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is { Value: not null })
        {
            ComposeLabelAbove(container, color, body =>
                body.Border((float)0.5)
                    .BorderColor(color)
                    .ShrinkVertical()
                    .Padding(3)
                    .Text(filledElement.Value.FirstOrDefault()).FontColor(color));
        }
    }
}
